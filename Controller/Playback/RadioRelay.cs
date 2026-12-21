using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace WiimControl;

sealed class RadioRelay : IDisposable
{
    private const int MaxRequestBytes = 8192;
    private const int MaxPlaylistBytes = 64 * 1024;
    private const int MaxPlaylistHops = 3;
    private const int BufferBytes = 16 * 1024;
    private static readonly TimeSpan HeaderTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(5);

    private static readonly string[] PlaylistTypes =
    [
        "audio/x-scpls", "audio/scpls", "application/pls+xml", "audio/x-mpegurl", "audio/mpegurl", "application/x-mpegurl",
        "application/vnd.apple.mpegurl", "video/x-ms-asf", "audio/x-ms-wax", "application/xspf+xml"
    ];
    private static readonly string[] PlaylistExtensions = [".pls", ".m3u", ".m3u8", ".asx", ".wax", ".xspf"];
    private static readonly Regex StreamTitlePattern = new(@"StreamTitle='(.*?)';(?=\s*$|\s*[A-Za-z]+=)", RegexOptions.Singleline);
    private static readonly Regex PlaylistLink = new(@"(?:href\s*=\s*""|<location>)\s*(https?://[^""<\s]+)", RegexOptions.IgnoreCase);

    private static readonly HttpClient Http = CreateClient();

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Uri _source;
    private readonly string _contentType;
    private string _title = string.Empty;

    public event Action<string>? TitleChanged;

    public Uri Address { get; }

    public string Title => _title;

    public string ContentType => _contentType;

    public LiveAudioStream OpenAudio()
    {
        var audio = new LiveAudioStream();
        _ = FeedAsync(audio);
        return audio;
    }

    private async Task FeedAsync(LiveAudioStream audio)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _source);
            request.Headers.Add("Icy-MetaData", "1");
            HttpResponseMessage response;
            using (var headers = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
            {
                headers.CancelAfter(HeaderTimeout);
                response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, headers.Token).ConfigureAwait(false);
                headers.CancelAfter(Timeout.InfiniteTimeSpan);
            }
            using (response)
            {
                if (!response.IsSuccessStatusCode) return;
                await using var upstream = await response.Content.ReadAsStreamAsync(_stop.Token).ConfigureAwait(false);
                await PumpAsync(upstream, audio, MetaInterval(response)).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException or HttpRequestException
                                       or EndOfStreamException or InvalidOperationException) { }
        finally
        {
            audio.Complete();
        }
    }

    private RadioRelay(Uri source, string contentType)
    {
        _source = source;
        _contentType = contentType;
        _listener.Start();
        int port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        Address = new Uri($"http://127.0.0.1:{port}/radio{ExtensionOf(contentType)}");
        _ = AcceptAsync();
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            ConnectTimeout = HeaderTimeout,
            AutomaticDecompression = DecompressionMethods.None,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"WiimControl/{typeof(RadioRelay).Assembly.GetName().Version?.ToString(2) ?? "1"}");
        return client;
    }

    private static string ExtensionOf(string contentType) => contentType switch
    {
        "audio/mpeg" or "audio/mp3" or "audio/mpeg3" => ".mp3",
        "audio/aac" or "audio/aacp" or "audio/x-aac" => ".aac",
        "audio/ogg" or "application/ogg" or "audio/opus" => ".ogg",
        "audio/flac" or "audio/x-flac" => ".flac",
        _ => string.Empty
    };

    public static async Task<(RadioRelay? Relay, Uri Direct)> StartAsync(Uri url)
    {
        var current = url;
        for (int hop = 0; hop <= MaxPlaylistHops; hop++)
        {
            using var timeout = new CancellationTokenSource(HeaderTimeout);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, current);
                request.Headers.Add("Icy-MetaData", "1");
                using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) return (null, current);
                var final = response.RequestMessage?.RequestUri ?? current;
                string type = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? string.Empty;
                string extension = Path.GetExtension(final.AbsolutePath).ToLowerInvariant();
                bool playlist = PlaylistTypes.Contains(type) ||
                                (PlaylistExtensions.Contains(extension) && !type.StartsWith("audio/", StringComparison.Ordinal) && type != "application/ogg");
                if (playlist)
                {
                    string text = await ReadTextAsync(response, timeout.Token).ConfigureAwait(false);
                    if (text.Contains("#EXT-X-", StringComparison.Ordinal) || FirstEntry(text, final) is not { } next) return (null, final);
                    current = next;
                    continue;
                }
                if (MetaInterval(response) <= 0 && !AudioFrameReader.Handles(type, out _)) return (null, final);
                return (new RadioRelay(final, type.Length > 0 ? type : "audio/mpeg"), final);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or InvalidOperationException or SocketException)
            {
                return (null, current);
            }
        }
        return (null, current);
    }

    private static async Task<string> ReadTextAsync(HttpResponseMessage response, CancellationToken token)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var buffer = new byte[MaxPlaylistBytes];
        int length = 0, read;
        while (length < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(length), token).ConfigureAwait(false)) > 0) length += read;
        return Encoding.UTF8.GetString(buffer, 0, length);
    }

    internal static Uri? FirstEntry(string text, Uri baseUri)
    {
        if (PlaylistLink.Match(text) is { Success: true } link && Uri.TryCreate(link.Groups[1].Value, UriKind.Absolute, out var linked)) return linked;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim().TrimStart('\uFEFF');
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith('[')) continue;
            if (line.StartsWith("File", StringComparison.OrdinalIgnoreCase) && line.IndexOf('=') is int equals and > 0) line = line[(equals + 1)..].Trim();
            else if (line.Contains('=')) continue;
            if (Uri.TryCreate(baseUri, line, out var entry) && entry.Scheme is "http" or "https") return entry;
        }
        return null;
    }

    private static int MetaInterval(HttpResponseMessage response) =>
        response.Headers.TryGetValues("icy-metaint", out var values) && int.TryParse(values.FirstOrDefault(), out int interval) && interval > 0 ? interval : 0;

    internal static string? StreamTitleOf(byte[] block)
    {
        string text = Encoding.UTF8.GetString(block).TrimEnd('\0');
        if (text.Contains('\uFFFD')) text = Encoding.Latin1.GetString(block).TrimEnd('\0');
        return StreamTitlePattern.Match(text) is { Success: true } match ? match.Groups[1].Value.Trim() : null;
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient tcp;
            try { tcp = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false); }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException) { return; }
            _ = ServeAsync(tcp);
        }
    }

    private async Task ServeAsync(TcpClient tcp)
    {
        using var _ = tcp;
        var client = tcp.GetStream();
        try
        {
            string? method;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
            {
                timeout.CancelAfter(RequestTimeout);
                method = await ReadMethodAsync(client, timeout.Token).ConfigureAwait(false);
            }
            if (method == null) return;
            using var request = new HttpRequestMessage(HttpMethod.Get, _source);
            request.Headers.Add("Icy-MetaData", "1");
            HttpResponseMessage response;
            using (var headers = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
            {
                headers.CancelAfter(HeaderTimeout);
                response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, headers.Token).ConfigureAwait(false);
                headers.CancelAfter(Timeout.InfiniteTimeSpan);
            }
            using (response)
            {
                if (!response.IsSuccessStatusCode)
                {
                    await client.WriteAsync("HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), _stop.Token).ConfigureAwait(false);
                    return;
                }
                await client.WriteAsync(Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 200 OK\r\nContent-Type: {_contentType}\r\nCache-Control: no-cache\r\nConnection: close\r\n\r\n"), _stop.Token).ConfigureAwait(false);
                if (method == "HEAD") return;
                await using var upstream = await response.Content.ReadAsStreamAsync(_stop.Token).ConfigureAwait(false);
                await PumpAsync(upstream, client, MetaInterval(response)).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException or HttpRequestException
                                       or EndOfStreamException or InvalidOperationException) { }
    }

    private async Task PumpAsync(Stream upstream, Stream client, int interval)
    {
        var buffer = new byte[BufferBytes];
        int untilMeta = interval;
        while (!_stop.IsCancellationRequested)
        {
            if (interval > 0 && untilMeta == 0)
            {
                await upstream.ReadExactlyAsync(buffer.AsMemory(0, 1), _stop.Token).ConfigureAwait(false);
                int length = buffer[0] * 16;
                if (length > 0)
                {
                    var block = new byte[length];
                    await upstream.ReadExactlyAsync(block, _stop.Token).ConfigureAwait(false);
                    if (StreamTitleOf(block) is { } title && title != _title)
                    {
                        _title = title;
                        TitleChanged?.Invoke(title);
                    }
                }
                untilMeta = interval;
                continue;
            }
            int wanted = interval > 0 ? Math.Min(buffer.Length, untilMeta) : buffer.Length;
            int read = await upstream.ReadAsync(buffer.AsMemory(0, wanted), _stop.Token).ConfigureAwait(false);
            if (read == 0) return;
            await client.WriteAsync(buffer.AsMemory(0, read), _stop.Token).ConfigureAwait(false);
            untilMeta -= read;
        }
    }

    private static async Task<string?> ReadMethodAsync(NetworkStream stream, CancellationToken token)
    {
        var buffer = new byte[MaxRequestBytes];
        int length = 0;
        while (length < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(length), token).ConfigureAwait(false);
            if (read == 0) return null;
            length += read;
            string text = Encoding.ASCII.GetString(buffer, 0, length);
            if (text.Contains("\r\n\r\n", StringComparison.Ordinal)) return text[..Math.Max(0, text.IndexOf(' '))];
        }
        return null;
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
    }
}
