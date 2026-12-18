namespace WiimControl;

sealed partial class WiimController
{
    internal async Task<List<(string Id, string Name)>?> SpotifyDeviceListAsync()
    {
        var (devices, _) = await SpotifyDevicesAsync().ConfigureAwait(false);
        return devices?.Select(d => (d.Id, d.Name)).ToList();
    }

    internal Task<string?> SpotifyPlayOnAsync(string deviceId, string deviceName, SpotifyPlayback playback) =>
        SpotifyStartAsync(deviceId, deviceName, playback);

    private static string SpotifyNotListed(string deviceName) =>
        $"Spotify doesn't list {deviceName} among your devices right now. Open Spotify on your phone or computer and play something on {deviceName} " +
        "with Spotify Connect once. After that it normally stays in the list, and Wiim Control can start Spotify on it.";
}
