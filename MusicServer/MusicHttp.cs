using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace WiimControl;

sealed class MusicHttp : IDisposable
{
    private const int MostHeaderBytes = 16 * 1024;
    private const int MostBodyBytes = 256 * 1024;
    private const int PortTries = 20;
    private const int SendBuffer = 128 * 1024;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);
    private static readonly IPNetwork[] HomeNetworks =
        [IPNetwork.Parse("10.0.0.0/8"), IPNetwork.Parse("172.16.0.0/12"), IPNetwork.Parse("192.168.0.0/16"), IPNetwork.Parse("169.254.0.0/16"), IPNetwork.Parse("100.64.0.0/10")];

    private sealed record Request(string Method, string Path, Dictionary<string, string> Headers, string Body, IPAddress Remote, string BaseUrl)
    {
        public string Header(string name) => Headers.GetValueOrDefault(name, string.Empty);
    }

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly Func<MusicCatalog> _catalog;
    private readonly Func<uint> _updateId;
    private readonly Func<string> _description;
    private readonly byte[] _icon;
    private readonly MusicEvents _events;

    public event Action<MusicTrack>? Playing;

    public int Port { get; }

    public MusicHttp(int port, Func<MusicCatalog> catalog, Func<uint> updateId, Func<string> description, byte[] icon, MusicEvents events)
    {
        (_catalog, _updateId, _description, _icon, _events) = (catalog, updateId, description, icon, events);
        (_listener, Port) = Listen(port);
        _ = AcceptAsync();
    }

    private static (TcpListener Listener, int Port) Listen(int first)
    {
        for (int port = first; ; port++)
        {
            var listener = new TcpListener(IPAddress.Any, port);
            try
            {
                if (OperatingSystem.IsWindows()) listener.ExclusiveAddressUse = true;
                listener.Start();
                return (listener, port);
            }
            catch (SocketException) when (port < first + PortTries) { listener.Dispose(); }
        }
    }

    internal static bool IsHomeAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return IPAddress.IsLoopback(address) || HomeNetworks.Any(n => n.Contains(address));
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false); }
            catch (SocketException) when (!_stop.IsCancellationRequested) { continue; }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException or InvalidOperationException) { return; }
            _ = ServeAsync(client);
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var _ = client;
        try
        {
            if (client.Client.RemoteEndPoint is not IPEndPoint remote || client.Client.LocalEndPoint is not IPEndPoint local || !IsHomeAddress(remote.Address)) return;
            client.NoDelay = true;
            var stream = client.GetStream();
            Request? request;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
            {
                timeout.CancelAfter(RequestTimeout);
                request = await ReadAsync(stream, remote.Address, $"http://{local.Address}:{local.Port}", timeout.Token).ConfigureAwait(false);
            }
            if (request == null) return;
            await AnswerAsync(stream, request).ConfigureAwait(false);
            client.Client.Shutdown(SocketShutdown.Send);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
        catch (Exception ex) { ErrorLog.Unexpected("Music server", ex); }
    }

    private static async Task<Request?> ReadAsync(NetworkStream stream, IPAddress remote, string baseUrl, CancellationToken token)
    {
        var buffer = new byte[MostHeaderBytes];
        int length = 0, end;
        while ((end = buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8)) < 0)
        {
            if (length == buffer.Length) return null;
            int read = await stream.ReadAsync(buffer.AsMemory(length), token).ConfigureAwait(false);
            if (read == 0) return null;
            length += read;
        }
        var lines = Encoding.Latin1.GetString(buffer, 0, end).Split("\r\n");
        if (lines[0].Split(' ') is not [var method, var target, ..]) return null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines.Skip(1))
            if (line.IndexOf(':') is var colon and > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        if (headers.GetValueOrDefault("Expect", string.Empty).Equals("100-continue", StringComparison.OrdinalIgnoreCase))
            await stream.WriteAsync("HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray(), token).ConfigureAwait(false);
        string body = string.Empty;
        if (headers.GetValueOrDefault("Transfer-Encoding", string.Empty).Contains("chunked", StringComparison.OrdinalIgnoreCase)) return null;
        if (int.TryParse(headers.GetValueOrDefault("Content-Length"), NumberStyles.None, CultureInfo.InvariantCulture, out int size) && size > 0)
        {
            if (size > MostBodyBytes) return null;
            var bytes = new byte[size];
            int have = Math.Min(size, length - end - 4);
            buffer.AsSpan(end + 4, have).CopyTo(bytes);
            await stream.ReadExactlyAsync(bytes.AsMemory(have), token).ConfigureAwait(false);
            body = Encoding.UTF8.GetString(bytes);
        }
        if (Uri.TryCreate(target, UriKind.Absolute, out var absolute) && absolute.Scheme == Uri.UriSchemeHttp) target = absolute.AbsolutePath;
        int query = target.IndexOf('?');
        return new Request(method, query < 0 ? target : target[..query], headers, body, remote, baseUrl);
    }

    private static bool IsAddressedByNumber(string host)
    {
        int colon = host.LastIndexOf(':');
        return host.Length == 0 || IPAddress.TryParse(colon > 0 ? host[..colon] : host, out _);
    }

    private Task AnswerAsync(NetworkStream stream, Request request)
    {
        if (!IsAddressedByNumber(request.Header("Host"))) return SendAsync(stream, request, 403, "text/plain", []);
        string path = request.Path;
        if (request.Method is "GET" or "HEAD")
        {
            if (path.StartsWith("/music/", StringComparison.Ordinal)) return SendMusicAsync(stream, request, IdOf(path));
            if (path.StartsWith("/art/", StringComparison.Ordinal)) return SendCoverAsync(stream, request, IdOf(path));
            return path switch
            {
                MusicDescription.DescriptionPath => SendXmlAsync(stream, request, 200, _description()),
                MusicDescription.DirectoryPath => SendXmlAsync(stream, request, 200, MusicDescription.DirectoryXml),
                MusicDescription.ConnectionPath => SendXmlAsync(stream, request, 200, MusicDescription.ConnectionXml),
                MusicDescription.IconPath => SendAsync(stream, request, 200, "image/png", _icon),
                _ => SendAsync(stream, request, 404, "text/plain", [])
            };
        }
        if (request.Method == "POST" && path is (MusicDescription.DirectoryControl or MusicDescription.ConnectionControl))
        {
            string service = path == MusicDescription.DirectoryControl ? MusicDescription.DirectoryType : MusicDescription.ConnectionType;
            var reply = MusicControl.Answer(request.Body, service, _catalog(), _updateId(), request.BaseUrl);
            return SendXmlAsync(stream, request, reply.Ok ? 200 : 500, reply.Body);
        }
        if (path is MusicDescription.DirectoryEvents or MusicDescription.ConnectionEvents)
        {
            bool directory = path == MusicDescription.DirectoryEvents;
            if (request.Method == "SUBSCRIBE")
                return _events.Subscribe(request.Header("CALLBACK"), request.Header("SID"), directory, request.Remote) is { } sid
                    ? SendAsync(stream, request, 200, null, [], $"SID: {sid}\r\nTIMEOUT: Second-{(int)MusicEvents.Lifetime.TotalSeconds}\r\n")
                    : SendAsync(stream, request, 412, null, []);
            if (request.Method == "UNSUBSCRIBE") return SendAsync(stream, request, _events.Unsubscribe(request.Header("SID")) ? 200 : 412, null, []);
        }
        return SendAsync(stream, request, 405, "text/plain", []);
    }

    private static string IdOf(string path)
    {
        string name = path[(path.LastIndexOf('/') + 1)..];
        int dot = name.IndexOf('.');
        return dot < 0 ? name : name[..dot];
    }

    private static string Reason(int code) => code switch
    {
        200 => "OK", 206 => "Partial Content", 403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed", 412 => "Precondition Failed",
        416 => "Range Not Satisfiable", _ => "Internal Server Error"
    };

    private static byte[] Head(int code, string? type, long length, string extra) => Encoding.Latin1.GetBytes(string.Create(CultureInfo.InvariantCulture,
        $"HTTP/1.1 {code} {Reason(code)}\r\nServer: {MusicSsdp.ServerName}\r\nDate: {DateTime.UtcNow:R}\r\n{(type == null ? "" : $"Content-Type: {type}\r\n")}Content-Length: {length}\r\n{extra}Connection: close\r\n\r\n"));

    private Task SendXmlAsync(NetworkStream stream, Request request, int code, string xml) =>
        SendAsync(stream, request, code, "text/xml; charset=\"utf-8\"", Encoding.UTF8.GetBytes(xml), "EXT:\r\n");

    private async Task SendAsync(NetworkStream stream, Request request, int code, string? type, byte[] body, string extra = "")
    {
        await stream.WriteAsync(Head(code, type, body.Length, extra), _stop.Token).ConfigureAwait(false);
        if (request.Method != "HEAD" && body.Length > 0) await stream.WriteAsync(body, _stop.Token).ConfigureAwait(false);
    }

    private async Task SendCoverAsync(NetworkStream stream, Request request, string id)
    {
        var image = _catalog().Find(id)?.Track is { HasCover: true } track ? await Task.Run(() => MusicFileReader.ReadCover(track)).ConfigureAwait(false) : null;
        if (image == null) await SendAsync(stream, request, 404, "text/plain", []).ConfigureAwait(false);
        else await SendAsync(stream, request, 200, ImageType(image), image, "transferMode.dlna.org: Interactive\r\n").ConfigureAwait(false);
    }

    private static string ImageType(ReadOnlySpan<byte> image) =>
        image.Length > 4 && image[0] == 0x89 && image[1..].StartsWith("PNG"u8) ? "image/png"
        : image.StartsWith("GIF8"u8) ? "image/gif"
        : image.StartsWith("BM"u8) ? "image/bmp"
        : image.Length > 12 && image[8..].StartsWith("WEBP"u8) ? "image/webp"
        : "image/jpeg";

    internal static (long From, long To)? ParseRange(string header, long size)
    {
        if (!header.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) || header.Contains(',')) return null;
        if (header[6..].Split('-') is not [var first, var last]) return null;
        bool hasFirst = long.TryParse(first.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long from);
        bool hasLast = long.TryParse(last.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long to);
        if (!hasFirst) return hasLast ? (Math.Max(0, size - to), size - 1) : null;
        return (from, hasLast ? Math.Min(to, size - 1) : size - 1);
    }

    private async Task SendMusicAsync(NetworkStream stream, Request request, string id)
    {
        if (_catalog().Find(id)?.Track is not { } track)
        {
            await SendAsync(stream, request, 404, "text/plain", []).ConfigureAwait(false);
            return;
        }
        FileStream file;
        try { file = new FileStream(track.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, SendBuffer, FileOptions.Asynchronous | FileOptions.SequentialScan); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await SendAsync(stream, request, 404, "text/plain", []).ConfigureAwait(false);
            return;
        }
        await using (file)
        {
            string mime = MusicDidl.MimeOf(track.Path);
            string extra = $"Accept-Ranges: bytes\r\ntransferMode.dlna.org: Streaming\r\ncontentFeatures.dlna.org: {MusicDidl.Features(mime)}\r\n";
            long size = file.Length, from = 0, to = size - 1;
            bool part = false;
            if (ParseRange(request.Header("Range"), size) is { } range)
            {
                (from, to) = range;
                if (from >= size || to < from)
                {
                    await SendAsync(stream, request, 416, mime, [], $"Content-Range: bytes */{size}\r\n").ConfigureAwait(false);
                    return;
                }
                part = true;
                extra += string.Create(CultureInfo.InvariantCulture, $"Content-Range: bytes {from}-{to}/{size}\r\n");
            }
            await stream.WriteAsync(Head(part ? 206 : 200, mime, to - from + 1, extra), _stop.Token).ConfigureAwait(false);
            if (request.Method == "HEAD") return;
            Playing?.Invoke(track);
            file.Position = from;
            var buffer = new byte[SendBuffer];
            long left = to - from + 1;
            while (left > 0)
            {
                int read = await file.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, left)), _stop.Token).ConfigureAwait(false);
                if (read == 0) break;
                await stream.WriteAsync(buffer.AsMemory(0, read), _stop.Token).ConfigureAwait(false);
                left -= read;
            }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
    }
}
