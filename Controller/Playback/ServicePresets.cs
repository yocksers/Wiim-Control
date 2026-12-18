using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;

namespace WiimControl;

sealed partial class WiimController
{
    private const string SpotifyPresetSource = "SPOTIFY";
    private const string PresetQueueMark = "_#~";
    private static readonly TimeSpan SpotifyPresetWait = TimeSpan.FromSeconds(20);

    private static string PresetQueueName(string name) =>
        $"{(name.Length > 0 ? name : "Preset")}{PresetQueueMark}{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}";

    private static string ServicePresetKey(string name, string source, string pictureUrl, bool songList) =>
        Tag("Name", name) + Tag("Source", source) + Tag("PicUrl", pictureUrl) + EmptyKey +
        (songList ? Tag("ContentType", "songlist") : string.Empty) + Tag("Loop", "0") + Tag("Shuffle", "0");

    private static string PresetQueueContext(string listName, IEnumerable<XElement> info) =>
        "<?xml version=\"1.0\"?>" + new XElement("PlayList",
            new XElement("ListName", listName),
            new XElement("ListInfo", info),
            new XElement("Tracks")).ToString(SaveOptions.DisableFormatting);

    private async Task<string?> StoreQueuePresetAsync(string ip, int number, string listName, string source, string pictureUrl, string queueContext)
    {
        if (await QueueCallAsync(ip, "BackUpQueue", ("QueueContext", queueContext)).ConfigureAwait(false) == null)
            return "The device didn't accept the preset. Check that it's switched on and reachable.";
        string? replaced = null;
        bool saved = await UpdateKeyAsync(ip, number, old =>
        {
            replaced = KeyValue(old, "Name");
            return ServicePresetKey(listName, source, pictureUrl, songList: true);
        }, stored => KeyValue(stored, "Name") == listName).ConfigureAwait(false);
        if (!saved)
        {
            await QueueCallAsync(ip, "DeleteQueue", ("QueueName", listName)).ConfigureAwait(false);
            return "The device didn't save the preset.";
        }
        if (replaced is { Length: > 0 } old && old.Contains(PresetQueueMark, StringComparison.Ordinal) && old != listName)
            await QueueCallAsync(ip, "DeleteQueue", ("QueueName", old)).ConfigureAwait(false);
        return null;
    }

    private async Task<string> TidalUserIdAsync() =>
        await TidalGetAsync("/users/me").ConfigureAwait(false) is { } me ? SpotifyText(SpotifyObject(me, "data"), "id") : string.Empty;

    internal async Task<string?> SaveTidalPresetAsync(string ip, int number, TidalItem item, string pictureUrl)
    {
        string id = Uri.EscapeDataString(item.Id);
        string country = Uri.EscapeDataString(TidalCountry);
        string? address = item.Kind switch
        {
            "playlist" => $"https://api.tidal.com/v1/playlists/{id}/items?countryCode={country}&order=INDEX&orderDirection=ASC&offset=0&limit=50",
            "album" => $"https://api.tidal.com/v1/albums/{id}/tracks?countryCode={country}&offset=0&limit=50",
            _ => null
        };
        if (address == null) return "Only playlists and albums can be saved as presets.";
        string listName = PresetQueueName(item.Name);
        string userId = await TidalUserIdAsync().ConfigureAwait(false);
        var info = new List<XElement>
        {
            new("SourceName", TidalSource), new("SearchUrl", address), new("MarkSearch", "0"), new("PicUrl", pictureUrl),
            new("TrackNumber", "0"), new("TotalNumber", "0"), new("Quality", "0"), new("requestQuality", "HI_RES"),
            new("UpdateTime", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)), new("LastPlayIndex", "1")
        };
        if (userId.Length > 0) info.Add(new XElement("UserId", userId));
        info.AddRange([new XElement("ContentType", "songlist"), new XElement("StationBackup", "0"), new XElement("StreamType", item.Kind),
            new XElement("StreamId", item.Id), new XElement("ShowName", item.Name)]);
        return await StoreQueuePresetAsync(ip, number, listName, TidalSource, pictureUrl, PresetQueueContext(listName, info)).ConfigureAwait(false);
    }

    internal async Task<string?> SaveDeezerPresetAsync(string ip, int number, DeezerItem item, string pictureUrl)
    {
        if (item.Kind is not ("playlist" or "album")) return "Only playlists and albums can be saved as presets.";
        if (await DeezerAccountAsync(ip).ConfigureAwait(false) is not { } account)
            return "The device didn't answer. Check that it's switched on and reachable.";
        if (account.BaseUrl.Length == 0 || account.User.Length == 0)
            return "Deezer isn't signed in on this device. Sign in to Deezer in the WiiM Home app (Browse, then Deezer) first.";
        string listName = PresetQueueName(item.Name);
        XElement[] info =
        [
            new("SourceName", DeezerSource), new("SearchUrl", $"{account.BaseUrl}/deezer/{item.Kind}/{Uri.EscapeDataString(item.Id)}"),
            new("PicUrl", pictureUrl), new("ContentType", "songlist"), new("requestQuality", "LOSSLESS"), new("Login_username", account.User),
            new("TrackNumber", "0"), new("TotalNumber", "0"), new("LastPlayIndex", "1")
        ];
        return await StoreQueuePresetAsync(ip, number, listName, DeezerSource, pictureUrl, PresetQueueContext(listName, info)).ConfigureAwait(false);
    }

    private async Task<bool> SpotifyPlayingOnAsync(string ip, string contextUri)
    {
        var deadline = DateTime.UtcNow + SpotifyPresetWait;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(1000).ConfigureAwait(false);
            string? status = await SendToDeviceAsync(ip, "getPlayerStatus").ConfigureAwait(false);
            if (JsonField(status, "mode") != "31" || JsonField(status, "status") != "play") continue;
            if (await SpotifyPlayerAsync().ConfigureAwait(false) is { Playing: true } player && player.ContextUri == contextUri) return true;
        }
        return false;
    }

    internal async Task<string?> SaveSpotifyPresetAsync(string ip, int number, SpotifyItem item, string pictureUrl, Func<Task<string?>> startPlayback)
    {
        if (item.Kind is not ("playlist" or "album")) return "Only playlists and albums can be saved as presets.";
        if (await startPlayback().ConfigureAwait(false) is { } problem) return problem;
        if (!await SpotifyPlayingOnAsync(ip, item.Uri).ConfigureAwait(false))
            return $"{item.Name} didn't start on the device, so it couldn't be saved. Try again in a moment.";
        var reply = await QueueCallAsync(ip, "SetSpotifyPreset", ("KeyIndex", number.ToString(CultureInfo.InvariantCulture))).ConfigureAwait(false);
        if (reply == null) return "The device didn't save the preset.";
        string name = Child(reply, "Result") is { Length: > 0 } result ? result : item.Name;
        if (pictureUrl.Length == 0)
            pictureUrl = await SendToDeviceAsync(ip, "getMetaInfo").ConfigureAwait(false) is { } meta && SpotifyArtOf(meta) is { Length: > 0 } art ? art : string.Empty;
        bool saved = await UpdateKeyAsync(ip, number, _ => ServicePresetKey(name, SpotifyPresetSource, pictureUrl, songList: false),
            stored => KeyValue(stored, "Source") == SpotifyPresetSource && KeyValue(stored, "Name") == name).ConfigureAwait(false);
        return saved ? null : "The device didn't save the preset.";
    }

    private static string SpotifyArtOf(string metaInfo)
    {
        try
        {
            using var doc = JsonDocument.Parse(metaInfo);
            return doc.RootElement.TryGetProperty("metaData", out var data) && data.TryGetProperty("albumArtURI", out var art) ? art.GetString() ?? string.Empty : string.Empty;
        }
        catch (JsonException) { return string.Empty; }
    }
}
