using System.Text.Json;

namespace WiimControl;

sealed record UsbDrive(string Ip, bool HasDatabase, bool Error);

sealed partial class WiimController
{
    private const int UsbServerPort = 8200;

    internal async Task<List<UsbDrive>> GetUsbDrivesAsync()
    {
        var devices = _knownDevices.Where(d => !IsLocalIp(d.Ip)).ToList();
        var found = await Task.WhenAll(devices.Select(async device =>
        {
            string? status = await SendToDeviceAsync(device.Ip, "getStatusEx").ConfigureAwait(false);
            return JsonField(status, "udisk") == "1"
                ? new UsbDrive(device.Ip, JsonField(status, "files_db") == "1", JsonField(status, "udisk_error") is { Length: > 0 } error && error != "0")
                : null;
        })).ConfigureAwait(false);
        return found.OfType<UsbDrive>().ToList();
    }

    internal async Task<bool> StartUsbScanAsync(string ip, bool rebuild) =>
        ReplyIsOk(await SendToDeviceAsync(ip, rebuild ? "mediaserver:rebuild:" : "mediaserver:scan:").ConfigureAwait(false));

    internal async Task<int?> UsbScanFilesAsync(string ip)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            string text = await _http.GetStringAsync($"http://{ip}:{UsbServerPort}/json_status", timeout.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.TryGetProperty("audio_files", out var files) && files.TryGetInt32(out int count) ? count : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return null; }
    }

    internal async Task<bool> EjectUsbAsync(string ip) =>
        ReplyIsOk(await SendToDeviceAsync(ip, "mediaserver:udiskumount").ConfigureAwait(false));

    internal string? UsbServerDevice(MediaServer server)
    {
        if (server.IsShare || server.IsPlex || server.IsEmbyJellyfin || server.IsRoon || server.IsLyrion) return null;
        if (!Uri.TryCreate(server.ContentDirectoryUrl, UriKind.Absolute, out var url) || url.Port != UsbServerPort) return null;
        return _knownDevices.Any(d => d.Ip == url.Host) ? url.Host : null;
    }

    internal string UsbDriveName(string ip) => $"USB drive ({DeviceNameOf(ip)})";
}
