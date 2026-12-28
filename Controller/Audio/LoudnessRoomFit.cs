using System.Text.Json;

namespace WiimControl;

sealed partial class WiimController
{
    internal const string LoudnessRoomFitSource = "\u0001roomfit";
    internal const int RoomFitBandCount = 12;
    internal const int RoomFitUsableBands = 10;
    private readonly Dictionary<string, string> _loudnessRoomFitProfile = new();

    private sealed record RoomFitLive(bool Enabled, string Name, bool Split, PeqBand[] Stereo, PeqBand[]? Left, PeqBand[]? Right);

    private static bool IsRoomFitTarget(string source) => source == LoudnessRoomFitSource;

    private string LoudnessTargetName(string ip, string source) => IsRoomFitTarget(source) ? "RoomFit" : InputName(ip, source);

    private static PeqBand FlatRoomFitBand(int index) => new(PeqFilter.Off, index == RoomFitBandCount - 1 ? 20000 : 18000, 0.25, 0);

    private static (int Bass, int Treble, int Deep) RoomFitBandsOf(LoudnessSettings settings) =>
        (Math.Clamp(settings.RoomFitBass, 1, RoomFitUsableBands) - 1, Math.Clamp(settings.RoomFitTreble, 1, RoomFitUsableBands) - 1,
            settings.DeepBass ? Math.Clamp(settings.RoomFitDeep, 1, RoomFitUsableBands) - 1 : -1);

    private static LoudnessSettings RoomFitAsPeq(LoudnessSettings settings)
    {
        var (bass, treble, deep) = RoomFitBandsOf(settings);
        return settings with { BassBand = bass + 1, TrebleBand = treble + 1, DeepBand = deep >= 0 ? deep + 1 : settings.DeepBand };
    }

    private static PeqState RoomFitPeq(RoomFitLive live) =>
        new(live.Enabled, live.Name, live.Split, live.Stereo, live.Left ?? live.Stereo, live.Right ?? live.Stereo);

    private static EqSourceMode RoomFitMode(bool enabled) => new(LoudnessRoomFitSource, PeqPlugin, enabled);

    private bool RoomFitWasOff(string ip)
    {
        string key = SavedPeqKey(ip, LoudnessRoomFitSource);
        lock (_loudnessSavedLock) return _loudnessSaved.TryGetValue(key, out var saved) && !saved.Enabled;
    }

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
            if (stereo is not { Length: >= RoomFitUsableBands }) return null;
            return new RoomFitLive(root.TryGetProperty("EQStat", out var stat) && stat.GetString() == "On",
                root.TryGetProperty("Name", out var name) ? name.GetString() ?? string.Empty : string.Empty,
                split && left != null && right != null, stereo, split ? left : null, split ? right : null);
        }
        catch (JsonException) { return null; }
    }

    private async Task<LoudnessTarget?> RoomFitLoudnessTargetAsync(string ip, LoudnessSettings settings)
    {
        var (bass, treble, deep) = RoomFitBandsOf(settings);
        if (await RoomFitLiveAsync(ip).ConfigureAwait(false) is not { } live) return null;
        DropOutdatedPeq(ip, LoudnessRoomFitSource, RoomFitPeq(live), RoomFitAsPeq(settings));
        if (!live.Enabled)
        {
            if (!HasSavedPeq(ip, LoudnessRoomFitSource))
            {
                RememberWholePeq(ip, LoudnessRoomFitSource, RoomFitPeq(live), RoomFitMode(false));
                await SaveConfigNowAsync().ConfigureAwait(false);
            }
            if (!await SetRoomFitEnabledAsync(ip, true).ConfigureAwait(false)) return null;
            var flat = Enumerable.Range(0, live.Stereo.Length).Select(i => (i, FlatRoomFitBand(i))).ToList();
            bool ok = true;
            foreach (int channel in live.Split ? new[] { 1, 2 } : [0])
                ok &= await SetRoomFitBandsAsync(ip, live.Split, channel, flat).ConfigureAwait(false);
            if (!ok) return null;
            return new LoudnessTarget(LoudnessRoomFitSource, live.Split, FlatRoomFitBand(bass), FlatRoomFitBand(treble), deep >= 0 ? FlatRoomFitBand(deep) : null);
        }
        if (live.Name.Length > 0 && !RoomFitWasOff(ip)) _loudnessRoomFitProfile[ip] = live.Name;
        if (RememberPeq(ip, LoudnessRoomFitSource, RoomFitPeq(live), RoomFitMode(true), RoomFitAsPeq(settings))) await SaveConfigNowAsync().ConfigureAwait(false);
        var bands = live.Split ? live.Left! : live.Stereo;
        return new LoudnessTarget(LoudnessRoomFitSource, live.Split, bands[bass], bands[treble], deep >= 0 ? bands[deep] : null);
    }

    private string? RoomFitKeepName(string ip) => RoomFitWasOff(ip) ? null : _loudnessRoomFitProfile.GetValueOrDefault(ip);

    private async Task<bool> WriteRoomFitLoudnessAsync(string ip, bool split, LoudnessSettings settings, LoudnessBandSet set)
    {
        var (bass, treble, deep) = RoomFitBandsOf(settings);
        string? profile = RoomFitKeepName(ip);
        var writes = LoudnessWrites(bass, treble, deep, set);
        bool ok = true;
        foreach (int channel in split ? new[] { 1, 2 } : [0])
            ok &= await SetRoomFitBandsAsync(ip, split, channel, writes, profile).ConfigureAwait(false);
        return ok;
    }

    private async Task RestoreRoomFitAsync(string ip, LoudnessSettings settings, bool bandsOnly = false)
    {
        var (bass, treble, deep) = RoomFitBandsOf(settings);
        int[] bands = deep >= 0 ? [bass, treble, deep] : [bass, treble];
        if (HasSavedPeq(ip, LoudnessRoomFitSource))
            await RestoreSavedPeqAsync(ip, LoudnessRoomFitSource, bandsOnly ? bands : null).ConfigureAwait(false);
        if (!bandsOnly) _loudnessRoomFitProfile.Remove(ip);
    }
}
