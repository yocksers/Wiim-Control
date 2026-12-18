using System.Text.Json.Nodes;

namespace WiimControl;

sealed record BarLevels(double? SurroundTv, double? SurroundMusic, double? Height);

sealed record BarDelay(string Ip, string Name, double Ms, bool Micro);

sealed partial class WiimController
{
    internal const int HeightLeftChannel = 11;
    internal const int HeightRightChannel = 12;
    internal const int HeightBothChannel = 13;
    internal const double ChannelLevelMin = -12;
    internal const double ChannelLevelMax = 12;
    internal const string TvProfile = "TV";
    internal const string MusicProfile = "Music";
    private static readonly int[] SurroundLevelChannels = [5, 6];
    private static readonly int[] HeightLevelChannels = [3, 4];

    internal static bool IsWiimBar(string? project) => IsSoundbar(project) || project is "245" or "253";

    internal bool HasWiimBar => _knownDevices.Any(d => IsWiimBar(_deviceProjects.GetValueOrDefault(d.Ip)));

    internal bool IsKnownWiimBar(string ip) => IsWiimBar(_deviceProjects.GetValueOrDefault(ip));

    internal static string ChannelLevelsQuery(string profile, IEnumerable<int> channels) =>
        "EQGetChannels:" + new JsonObject { ["profile"] = profile, ["channels"] = new JsonArray(channels.Select(c => (JsonNode)c).ToArray()) }.ToJsonString();

    internal static string SurroundLevelCommand(string profile, double db)
    {
        double gain = ClampLevel(db);
        return "EQSetChannels:" + new JsonObject
        {
            ["profile"] = profile,
            ["channels"] = new JsonArray(SurroundLevelChannels.Select(c => (JsonNode)new JsonObject { ["ch"] = c, ["gain_db"] = gain }).ToArray())
        }.ToJsonString();
    }

    internal static string HeightLevelCommand(double db)
    {
        double gain = ClampLevel(db);
        return "EQSetChannels:" + new JsonObject
        {
            ["channels"] = new JsonArray(new[] { TvProfile, MusicProfile }
                .SelectMany(profile => HeightLevelChannels.Select(c => (JsonNode)new JsonObject { ["profile"] = profile, ["ch"] = c, ["gain_db"] = gain }))
                .ToArray())
        }.ToJsonString();
    }

    internal static double ClampLevel(double db) => Math.Clamp(Math.Round(db * 2) / 2, ChannelLevelMin, ChannelLevelMax);

    internal static Dictionary<int, double>? ParseChannelLevels(string? reply, string key = "channels")
    {
        try
        {
            if (JsonNode.Parse(reply ?? string.Empty) is not JsonObject root || !IsOk(root)) return null;
            var levels = new Dictionary<int, double>();
            foreach (var channel in (root[key] as JsonArray)?.OfType<JsonObject>() ?? [])
                if (UiInt(channel["ch"]) is int ch && double.TryParse(channel["gain_db"]?.ToString(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double gain))
                    levels[ch] = gain;
            return levels;
        }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private static bool IsOk(JsonObject root) => string.Equals(root["status"]?.ToString(), "OK", StringComparison.OrdinalIgnoreCase);

    internal static bool ChannelLevelsSet(string? reply)
    {
        try { return JsonNode.Parse(reply ?? string.Empty) is JsonObject root && IsOk(root); }
        catch (System.Text.Json.JsonException) { return false; }
    }

    private async Task<double?> GetChannelLevelAsync(string ip, string profile, int[] channels, int read)
    {
        var levels = ParseChannelLevels(await SendToDeviceAsync(ip, ChannelLevelsQuery(profile, channels)).ConfigureAwait(false));
        return levels != null && levels.TryGetValue(read, out double gain) ? gain : null;
    }

    internal async Task<BarLevels> GetBarLevelsAsync(string ip)
    {
        var tv = GetChannelLevelAsync(ip, TvProfile, SurroundLevelChannels, SurroundLevelChannels[0]);
        var music = GetChannelLevelAsync(ip, MusicProfile, SurroundLevelChannels, SurroundLevelChannels[0]);
        var height = GetChannelLevelAsync(ip, MusicProfile, HeightLevelChannels, HeightLevelChannels[1]);
        await Task.WhenAll(tv, music, height).ConfigureAwait(false);
        return new BarLevels(tv.Result, music.Result, height.Result);
    }

    internal async Task<bool> SetSurroundLevelAsync(string ip, string profile, double db) =>
        ChannelLevelsSet(await SendToDeviceAsync(ip, SurroundLevelCommand(profile, db)).ConfigureAwait(false));

    internal async Task<bool> SetHeightLevelAsync(string ip, double db) =>
        ChannelLevelsSet(await SendToDeviceAsync(ip, HeightLevelCommand(db)).ConfigureAwait(false));

    internal static JsonObject HomeTheaterSwitchBody(JsonObject? group, bool on, Func<string, string?> addressOf)
    {
        if (group == null) return new JsonObject();
        if (!on) return new JsonObject { ["group_id"] = "-1" };
        var body = new JsonObject { ["group_id"] = group["group_id"]?.ToString() };
        if (group["slavelist"] is JsonArray slaves)
            body["slavelist"] = new JsonArray(slaves.OfType<JsonObject>().Select(s =>
            {
                string uuid = s["uuid"]?.ToString() ?? string.Empty;
                return (JsonNode)new JsonObject { ["ipv4"] = addressOf(uuid) ?? s["ipv4"]?.ToString() ?? string.Empty, ["uuid"] = uuid };
            }).ToArray());
        return body;
    }

    internal async Task<bool> SetHomeTheaterOnAsync(string frontIp, bool on)
    {
        var groups = await GetNameGroupsAsync(frontIp).ConfigureAwait(false);
        if (groups == null || HomeTheaterGroup(groups) is not { } group) return false;
        var devices = await GetHomeTheaterDevicesAsync().ConfigureAwait(false);
        var members = (group["slavelist"] as JsonArray)?.OfType<JsonObject>().Select(s => s["uuid"]?.ToString()).OfType<string>().ToList() ?? [];
        bool direct = SurroundNetworkType(group) == DirectSurround;
        var body = HomeTheaterSwitchBody(group, on, uuid => direct ? null : devices.FirstOrDefault(d => SameDeviceId(d.Uuid, uuid))?.Ip);
        if (!CommandSucceeded(await SendToDeviceAsync(frontIp, "multiroom:setcurrentnamegroup:" + body.ToJsonString()).ConfigureAwait(false))) return false;
        if (!on) await RestoreOwnGroupsAsync(members).ConfigureAwait(false);
        return true;
    }

    internal async Task<List<BarDelay>> GetBarDelaysAsync(IEnumerable<(string Ip, string Name)> devices)
    {
        var delays = await Task.WhenAll(devices.Select(async d =>
        {
            var sync = await GetSyncAudioAsync(d.Ip).ConfigureAwait(false);
            return sync.ExtraDelayMs is double ms ? new BarDelay(d.Ip, d.Name, ms, sync.MicroDelay) : null;
        })).ConfigureAwait(false);
        return delays.OfType<BarDelay>().ToList();
    }
}
