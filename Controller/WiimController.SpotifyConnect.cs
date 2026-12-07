using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace WiimControl;

sealed partial class WiimController
{
    private const string SpotifyConnectService = "_spotify-connect._tcp.local";
    private const int SpotifyConnectFallbackPort = 5356;
    private static readonly TimeSpan SpotifyConnectBrowse = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SpotifyConnectAppear = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan SpotifyConnectPoll = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan SpotifyConnectRelearn = TimeSpan.FromMinutes(5);
    private readonly ConcurrentDictionary<string, string> _spotifyConnectNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (int Port, string Path)> _spotifyConnectServices = new();
    private DateTime _spotifyConnectLearned = DateTime.MinValue;

    private bool SpotifyCanWakeDevices => _spotifyScopes.Split(' ').Contains("streaming");

    internal static bool LooksLikeConnectId(string name) => name.Length == 40 && name.All(Uri.IsHexDigit);

    private string SpotifyDeviceShownName(string name) => _spotifyConnectNames.GetValueOrDefault(name) ?? name;

    private async Task LearnSpotifyConnectNamesAsync(bool force = false)
    {
        if (!force && DateTime.UtcNow - _spotifyConnectLearned < SpotifyConnectRelearn) return;
        _spotifyConnectLearned = DateTime.UtcNow;
        var devices = _knownDevices.Where(d => !IsLocalIp(d.Ip)).ToList();
        await Task.WhenAll(devices.Select(async device =>
        {
            if (await SpotifyConnectInfoAsync(device.Ip).ConfigureAwait(false) is { } info && JsonText(info, "deviceID") is { Length: > 0 } id)
                _spotifyConnectNames[id] = device.Name;
        })).ConfigureAwait(false);
    }

    private async Task<string?> WakeSpotifyDeviceAsync(string deviceName)
    {
        if (!SpotifyCanWakeDevices || _spotifyUserId.Length == 0) return null;
        int index = _knownDevices.FindIndex(d => d.Name.Equals(deviceName, StringComparison.OrdinalIgnoreCase));
        if (index < 0 || IsLocalIp(_knownDevices[index].Ip)) return null;
        var device = _knownDevices[index];
        if (await SpotifyConnectInfoAsync(device.Ip).ConfigureAwait(false) is not { } info) return null;
        if (JsonText(info, "tokenType") != "accesstoken") return null;
        string connectId = JsonText(info, "deviceID");
        if (connectId.Length > 0) _spotifyConnectNames[connectId] = device.Name;
        if (await SpotifyAccessTokenAsync(false).ConfigureAwait(false) is not { } token) return null;
        var reply = await SpotifyConnectCallAsync(device.Ip, HttpMethod.Post, new Dictionary<string, string>
        {
            ["action"] = "addUser", ["userName"] = _spotifyUserId, ["blob"] = token, ["clientKey"] = string.Empty, ["tokenType"] = "accesstoken",
            ["deviceName"] = device.Name
        }).ConfigureAwait(false);
        if (reply is not { } answer || !answer.TryGetProperty("status", out var status) || status.ValueKind != JsonValueKind.Number || status.GetInt32() != 101) return null;
        var until = DateTime.UtcNow + SpotifyConnectAppear;
        while (DateTime.UtcNow < until)
        {
            await Task.Delay(SpotifyConnectPoll).ConfigureAwait(false);
            if ((await SpotifyDevicesAsync().ConfigureAwait(false)).Devices is { } listed &&
                MatchSpotifyDevice(listed.Select(d => (d.Id, d.Name)), device.Name) is { } id) return id;
        }
        return null;
    }

    private async Task<JsonElement?> SpotifyConnectInfoAsync(string ip) =>
        await SpotifyConnectCallAsync(ip, HttpMethod.Get, new Dictionary<string, string> { ["action"] = "getInfo", ["version"] = "2.9.0" }).ConfigureAwait(false);

    private async Task<JsonElement?> SpotifyConnectCallAsync(string ip, HttpMethod method, Dictionary<string, string> fields)
    {
        foreach (bool fresh in new[] { false, true })
        {
            if (await SpotifyConnectServiceAsync(ip, fresh).ConfigureAwait(false) is not { } service) return null;
            try
            {
                string url = $"http://{ip}:{service.Port}{service.Path}";
                using var request = method == HttpMethod.Get
                    ? new HttpRequestMessage(HttpMethod.Get, url + "?" + string.Join('&', fields.Select(f => $"{f.Key}={Uri.EscapeDataString(f.Value)}")))
                    : new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(fields) };
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
                string text = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(text);
                return doc.RootElement.Clone();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                _spotifyConnectServices.TryRemove(ip, out _);
            }
        }
        return null;
    }

    private async Task<(int Port, string Path)?> SpotifyConnectServiceAsync(string ip, bool fresh)
    {
        if (!fresh && _spotifyConnectServices.TryGetValue(ip, out var known)) return known;
        var found = await BrowseSpotifyConnectAsync(ip).ConfigureAwait(false);
        foreach (var (address, service) in found) _spotifyConnectServices[address] = service;
        if (found.TryGetValue(ip, out var service2)) return service2;
        return fresh ? null : (SpotifyConnectFallbackPort, "/zc");
    }

    private static async Task<Dictionary<string, (int Port, string Path)>> BrowseSpotifyConnectAsync(string near)
    {
        var found = new Dictionary<string, (int Port, string Path)>();
        try
        {
            IPAddress local;
            using (var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
            {
                probe.Connect(IPAddress.Parse(near), 9);
                local = ((IPEndPoint)probe.LocalEndPoint!).Address;
            }
            using var udp = new UdpClient(new IPEndPoint(local, 0));
            udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
            var query = new List<byte> { 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
            foreach (string label in SpotifyConnectService.Split('.'))
            {
                query.Add((byte)label.Length);
                query.AddRange(Encoding.ASCII.GetBytes(label));
            }
            query.AddRange([0, 0, 12, 0, 1]);
            var group = new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353);
            await udp.SendAsync(query.ToArray(), group).ConfigureAwait(false);
            using var stop = new CancellationTokenSource(SpotifyConnectBrowse);
            while (!stop.IsCancellationRequested)
            {
                UdpReceiveResult answer;
                try { answer = await udp.ReceiveAsync(stop.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
                if (ParseSpotifyConnectAnswer(answer.Buffer) is { } service) found[answer.RemoteEndPoint.Address.ToString()] = service;
            }
        }
        catch (Exception ex) when (ex is SocketException or FormatException or ObjectDisposedException) { }
        return found;
    }

    internal static (int Port, string Path)? ParseSpotifyConnectAnswer(byte[] data)
    {
        try
        {
            if (data.Length < 12) return null;
            int questions = data[4] << 8 | data[5];
            int records = (data[6] << 8 | data[7]) + (data[8] << 8 | data[9]) + (data[10] << 8 | data[11]);
            int offset = 12;
            for (int i = 0; i < questions; i++) offset = SkipDnsName(data, offset) + 4;
            int? port = null;
            string path = "/zc";
            bool spotify = false;
            for (int i = 0; i < records; i++)
            {
                string name = ReadDnsName(data, offset, out offset);
                int type = data[offset] << 8 | data[offset + 1];
                int length = data[offset + 8] << 8 | data[offset + 9];
                int start = offset + 10;
                if (name.Contains("_spotify-connect", StringComparison.OrdinalIgnoreCase))
                {
                    spotify = true;
                    if (type == 33 && length >= 6) port = data[start + 4] << 8 | data[start + 5];
                    if (type == 16)
                        for (int t = start; t < start + length;)
                        {
                            int size = data[t];
                            string entry = Encoding.UTF8.GetString(data, t + 1, size);
                            if (entry.StartsWith("CPath=", StringComparison.OrdinalIgnoreCase) && entry.Length > 6) path = entry[6..];
                            t += 1 + size;
                        }
                }
                offset = start + length;
            }
            return spotify && port is > 0 ? (port.Value, path.StartsWith('/') ? path : "/" + path) : null;
        }
        catch (IndexOutOfRangeException) { return null; }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    private static int SkipDnsName(byte[] data, int offset)
    {
        while (true)
        {
            int length = data[offset];
            if (length == 0) return offset + 1;
            if ((length & 0xC0) == 0xC0) return offset + 2;
            offset += 1 + length;
        }
    }

    private static string ReadDnsName(byte[] data, int offset, out int next)
    {
        var parts = new List<string>();
        next = -1;
        for (int jumps = 0; jumps < 20; jumps++)
        {
            int length = data[offset];
            if (length == 0)
            {
                if (next < 0) next = offset + 1;
                break;
            }
            if ((length & 0xC0) == 0xC0)
            {
                if (next < 0) next = offset + 2;
                offset = (length & 0x3F) << 8 | data[offset + 1];
                continue;
            }
            parts.Add(Encoding.UTF8.GetString(data, offset + 1, length));
            offset += 1 + length;
        }
        if (next < 0) next = offset;
        return string.Join('.', parts);
    }
}
