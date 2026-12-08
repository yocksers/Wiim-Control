using System.Text.Json;

namespace WiimControl;

sealed partial class WiimController
{
    internal const string LoudnessRoomFitSource = "\u0001roomfit";
    internal const int RoomFitBandCount = 12;
    private readonly Dictionary<string, string> _loudnessRoomFitProfile = new();
    private readonly Dictionary<string, (string Profile, bool Split, PeqBand[] Stereo, PeqBand[]? Left, PeqBand[]? Right)> _loudnessRoomFitWasOff = new();

    private sealed record RoomFitLive(bool Enabled, string Name, bool Split, PeqBand[] Stereo, PeqBand[]? Left, PeqBand[]? Right);

    private static bool IsRoomFitTarget(string source) => source == LoudnessRoomFitSource;

    private string LoudnessTargetName(string ip, string source) => IsRoomFitTarget(source) ? "RoomFit" : InputName(ip, source);

    private static PeqBand FlatRoomFitBand(int index) => new(PeqFilter.Off, index == RoomFitBandCount - 1 ? 20000 : 18000, 0.25, 0);

    private static (int Bass, int Treble) RoomFitBandsOf(LoudnessSettings settings) =>
        (Math.Clamp(settings.RoomFitBass, 1, RoomFitBandCount) - 1, Math.Clamp(settings.RoomFitTreble, 1, RoomFitBandCount) - 1);

    private async Task<RoomFitLive?> RoomFitLiveAsync(string ip)
    {
        string? reply = await SendEqJsonAsync(ip, "EQGetLV2SourceBandEx", new { EQLevel = RoomFitLevel, source_name = "", pluginURI = PeqPlugin }).ConfigureAwait(false);
        try
        {
            using var doc = JsonDocument.Parse(reply ?? string.Empty);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            PeqBand[]? Bands(string key) =>
                root.TryGetProperty(key, out var array) && array.ValueKind == JsonValueKind.Array ? ParsePeqBands(array, bandCount: null) : null;
            bool split = root.TryGetProperty("channelMode", out var mode) && mode.GetString() == "L/R";
            var left = Bands("EQBandL");
            var right = Bands("EQBandR");
            var stereo = Bands("EQBand") ?? left;
            if (stereo is not { Length: >= RoomFitBandCount }) return null;
            return new RoomFitLive(root.TryGetProperty("EQStat", out var stat) && stat.GetString() == "On",
                root.TryGetProperty("Name", out var name) ? name.GetString() ?? string.Empty : string.Empty,
                split && left != null && right != null, stereo, split ? left : null, split ? right : null);
        }
        catch (JsonException) { return null; }
    }

    private async Task<LoudnessTarget?> RoomFitLoudnessTargetAsync(string ip, LoudnessSettings settings)
    {
        var (bass, treble) = RoomFitBandsOf(settings);
        if (await RoomFitLiveAsync(ip).ConfigureAwait(false) is not { } live) return null;
        if (!live.Enabled)
        {
            if (!_loudnessRoomFitWasOff.ContainsKey(ip)) _loudnessRoomFitWasOff[ip] = (live.Name, live.Split, live.Stereo, live.Left, live.Right);
            if (!await SetRoomFitEnabledAsync(ip, true).ConfigureAwait(false)) return null;
            var flat = Enumerable.Range(0, RoomFitBandCount).Select(i => (i, FlatRoomFitBand(i))).ToList();
            bool ok = true;
            foreach (int channel in live.Split ? new[] { 1, 2 } : [0])
                ok &= await SetRoomFitBandsAsync(ip, live.Split, channel, flat).ConfigureAwait(false);
            if (!ok) return null;
            return new LoudnessTarget(LoudnessRoomFitSource, live.Split, FlatRoomFitBand(bass), FlatRoomFitBand(treble));
        }
        var bands = live.Split ? live.Left! : live.Stereo;
        if (live.Name.Length > 0 && !_loudnessRoomFitWasOff.ContainsKey(ip)) _loudnessRoomFitProfile[ip] = live.Name;
        return new LoudnessTarget(LoudnessRoomFitSource, live.Split, bands[bass], bands[treble]);
    }

    private async Task<bool> WriteRoomFitLoudnessAsync(string ip, bool split, LoudnessSettings settings, PeqBand low, PeqBand high)
    {
        var (bass, treble) = RoomFitBandsOf(settings);
        bool ok = true;
        foreach (int channel in split ? new[] { 1, 2 } : [0])
            ok &= await SetRoomFitBandsAsync(ip, split, channel, [(bass, low), (treble, high)]).ConfigureAwait(false);
        return ok;
    }

    private async Task RestoreRoomFitAsync(string ip, LoudnessSettings settings)
    {
        if (_loudnessRoomFitWasOff.Remove(ip, out var before))
        {
            _loudnessRoomFitProfile.Remove(ip);
            if (before.Profile.Length > 0 && await LoadRoomFitProfileAsync(ip, before.Profile, enabled: false).ConfigureAwait(false)) return;
            foreach (int channel in before.Split ? new[] { 1, 2 } : [0])
            {
                var bands = channel == 1 ? before.Left! : channel == 2 ? before.Right! : before.Stereo;
                await SetRoomFitBandsAsync(ip, before.Split, channel, bands.Select((b, i) => (i, b))).ConfigureAwait(false);
            }
            await SetRoomFitEnabledAsync(ip, false).ConfigureAwait(false);
            return;
        }
        if (_loudnessRoomFitProfile.Remove(ip, out var profile) && await LoadRoomFitProfileAsync(ip, profile, enabled: true).ConfigureAwait(false)) return;
        if (await RoomFitLiveAsync(ip).ConfigureAwait(false) is not { } live) return;
        var (bass, treble) = RoomFitBandsOf(settings);
        await WriteRoomFitLoudnessAsync(ip, live.Split, settings, FlatRoomFitBand(bass), FlatRoomFitBand(treble)).ConfigureAwait(false);
    }
}
