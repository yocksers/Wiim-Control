using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Xml.Linq;

namespace WiimControl;

sealed class MusicEvents : IDisposable
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);
    private const int MostListeners = 64;
    private static readonly XNamespace Ns = "urn:schemas-upnp-org:event-1-0";
    private static readonly HttpMethod Notify = new("NOTIFY");

    private sealed class Listener(Uri callback, bool directory)
    {
        public Uri Callback => callback;
        public bool Directory => directory;
        public DateTime Until { get; set; } = DateTime.UtcNow + Lifetime;
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public uint Sequence;
    }

    private readonly ConcurrentDictionary<string, Listener> _listeners = new(StringComparer.Ordinal);
    private readonly HttpClient _http = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false }) { Timeout = TimeSpan.FromSeconds(5) };
    private readonly Func<uint> _updateId;

    public MusicEvents(Func<uint> updateId) => _updateId = updateId;

    internal string? Subscribe(string callback, string sid, bool directory, IPAddress remote)
    {
        foreach (var old in _listeners.Where(l => l.Value.Until < DateTime.UtcNow)) _listeners.TryRemove(old);
        if (sid.Length > 0)
        {
            if (!_listeners.TryGetValue(sid, out var known)) return null;
            known.Until = DateTime.UtcNow + Lifetime;
            return sid;
        }
        var address = callback.Split('<', '>').Select(c => Uri.TryCreate(c, UriKind.Absolute, out var uri) ? uri : null)
            .FirstOrDefault(u => u is { Scheme: "http" } && IPAddress.TryParse(u.Host, out var host) && host.Equals(remote.MapToIPv4()));
        if (address == null || _listeners.Count >= MostListeners) return null;
        string id = "uuid:" + Guid.NewGuid();
        var listener = new Listener(address, directory);
        _listeners[id] = listener;
        _ = Task.Delay(200).ContinueWith(_ => SendAsync(id, listener), TaskScheduler.Default).Unwrap();
        return id;
    }

    internal bool Unsubscribe(string sid) => _listeners.TryRemove(sid, out _);

    internal void MusicChanged()
    {
        foreach (var (id, listener) in _listeners)
            if (listener.Directory) _ = SendAsync(id, listener);
    }

    private async Task SendAsync(string id, Listener listener)
    {
        await listener.Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            (string Name, string Value)[] values = listener.Directory
                ? [("SystemUpdateID", _updateId().ToString(System.Globalization.CultureInfo.InvariantCulture))]
                : [("SourceProtocolInfo", string.Join(',', MusicScanner.AudioTypes.Values.Distinct().Select(m => $"http-get:*:{m}:*"))), ("SinkProtocolInfo", ""), ("CurrentConnectionIDs", "0")];
            var body = new XElement(Ns + "propertyset", new XAttribute(XNamespace.Xmlns + "e", Ns), values.Select(v => new XElement(Ns + "property", new XElement(v.Name, v.Value))));
            using var request = new HttpRequestMessage(Notify, listener.Callback)
            {
                Content = new StringContent("<?xml version=\"1.0\" encoding=\"utf-8\"?>" + body.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "text/xml")
            };
            request.Headers.TryAddWithoutValidation("NT", "upnp:event");
            request.Headers.TryAddWithoutValidation("NTS", "upnp:propchange");
            request.Headers.TryAddWithoutValidation("SID", id);
            request.Headers.TryAddWithoutValidation("SEQ", listener.Sequence.ToString(System.Globalization.CultureInfo.InvariantCulture));
            listener.Sequence = listener.Sequence == uint.MaxValue ? 1 : listener.Sequence + 1;
            using var _ = await _http.SendAsync(request).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ObjectDisposedException) { }
        finally
        {
            listener.Gate.Release();
        }
    }

    public void Dispose()
    {
        _listeners.Clear();
        _http.Dispose();
    }
}
