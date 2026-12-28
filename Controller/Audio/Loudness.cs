using System.Globalization;
using Avalonia.Threading;

namespace WiimControl;

sealed record LoudnessSettings(bool On, int Reference, int Strength, int BassBand, int TrebleBand, bool Fixed = false, int Level = 20, bool CutMids = false, bool Group = false, int UpDelay = 5, int DownDelay = 5, bool RestorePeq = true,
    int BassFrequency = 180, int TrebleFrequency = 10000, bool Iso = false, int ReferenceSpl = 70, bool UseRoomFit = false,
    int RoomFitBass = 9, int RoomFitTreble = 10, bool DeepBass = false, int DeepBand = 8, int DeepFrequency = 50, int RoomFitDeep = 8, int SpeakerLow = 30,
    string InputLevels = "", bool KeepClear = false, int MusicLevel = 10, bool Measured = false, bool LimitToSpeakers = true)
{
    public static readonly LoudnessSettings Default = new(false, 50, 70, 9, 10, CutMids: true);
}

sealed record LoudnessBandSet(PeqBand Low, PeqBand High, PeqBand? Deep);

sealed partial class WiimController
{
    private sealed record LoudnessTarget(string Source, bool Split, PeqBand Low, PeqBand High, PeqBand? Deep);

    internal const int LoudnessMinBassFrequency = 20, LoudnessMaxBassFrequency = 1000;
    internal const int LoudnessMinTrebleFrequency = 1000, LoudnessMaxTrebleFrequency = 20000;
    internal const int LoudnessMinDeepFrequency = 20, LoudnessMaxDeepFrequency = 150;
    private const double LoudnessBassQ = 0.5;
    internal const int LoudnessClearBassFrequency = 120;
    private const double LoudnessClearBassQ = 0.7;
    private const double LoudnessClearFrom = 200, LoudnessClearTo = 1000;
    private const double LoudnessTrebleQ = 0.7;
    private const double LoudnessDeepQ = 0.7;
    private const double LoudnessDeepPerDb = 0.15;
    private const double LoudnessMaxDeep = 8;
    internal const int LoudnessMinSpeakerLow = 20, LoudnessMaxSpeakerLow = 150;
    internal const int LoudnessMaxInputLevel = 15;
    private const double LoudnessClipMargin = 1;
    private static readonly TimeSpan LoudnessUrgentGap = TimeSpan.FromMilliseconds(300);
    private readonly HashSet<string> _loudnessUrgent = [];
    private const double LoudnessDbPerStep = 0.75;
    private const double LoudnessBassPerDb = 0.3;
    private const double LoudnessTreblePerDb = 0.1;
    private const double LoudnessMaxBass = 12;
    private const double LoudnessMaxTreble = 6;
    internal const int LoudnessMinReference = 5;
    internal const int LoudnessMinStrength = 25;
    internal const int LoudnessMaxStrength = 200;
    internal const int LoudnessMaxLevel = 40;
    internal const int LoudnessMaxMusicLevel = 20;
    internal const int LoudnessFilmReferenceSpl = 85;
    internal static readonly int[] LoudnessMusicLevels = [0, 5, 10, 15];
    private static readonly TimeSpan LoudnessMinGap = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan LoudnessSettle = TimeSpan.FromMilliseconds(350);
    internal const int LoudnessMinDelay = 3, LoudnessMaxDelay = 50;
    private static readonly TimeSpan LoudnessWriteEcho = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan LoudnessOwnEcho = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan LoudnessExitWait = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan LoudnessWatchInterval = TimeSpan.FromSeconds(4);

    private readonly Dictionary<string, LoudnessSettings> _loudness = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _loudnessWanted = new();
    private readonly Dictionary<string, int> _loudnessVersion = new();
    private readonly Dictionary<string, int> _loudnessLastVolume = new();
    private readonly Dictionary<string, DateTime> _loudnessLastWrite = new();
    private readonly Dictionary<string, DateTime> _loudnessOwnChange = new();
    private readonly Dictionary<string, LoudnessTarget> _loudnessTargets = new();
    private readonly HashSet<string> _loudnessRunning = [];
    private readonly HashSet<string> _loudnessAgain = [];
    private readonly Dictionary<string, HashSet<string>> _loudnessSources = new();
    private readonly Dictionary<string, (int Volume, int Mode)> _loudnessSeen = new();
    private readonly Dictionary<string, string> _loudnessStatus = new();
    private readonly DispatcherTimer _loudnessWatch = new() { Interval = LoudnessWatchInterval };
    private bool _loudnessWatchHooked;

    private string LoudnessKey(string ip) =>
        _knownDevices.FirstOrDefault(d => d.Ip == ip) is { Uuid.Length: > 0 } device ? device.Uuid : ip;

    internal LoudnessSettings LoudnessFor(string ip) => _loudness.GetValueOrDefault(LoudnessKey(ip)) ?? LoudnessSettings.Default;

    private bool _loudnessAccepted;

    private readonly HashSet<string> _loudnessGroupMembers = [];

    private bool LoudnessActive(string ip) => _loudnessAccepted && _pinkIp != ip && EffectiveLoudness(ip).On;

    internal string? LoudnessGroupLeader(string ip) =>
        !LoudnessFor(ip).On && _multiroomCache?.LeaderOf.TryGetValue(ip, out var leader) == true && leader != ip &&
        LoudnessFor(leader) is { On: true, Group: true } && !IsWiimSub(_deviceProjects.GetValueOrDefault(ip)) ? leader : null;

    private LoudnessSettings EffectiveLoudness(string ip)
    {
        var own = LoudnessFor(ip);
        return LoudnessGroupLeader(ip) is { } leader
            ? LoudnessFor(leader) with { BassBand = own.BassBand, TrebleBand = own.TrebleBand, DeepBand = own.DeepBand, Group = false }
            : own;
    }

    private void SyncGroupLoudness(bool reapply = false)
    {
        var current = _knownDevices.Select(d => d.Ip).Where(ip => LoudnessGroupLeader(ip) != null).ToHashSet();
        foreach (string left in _loudnessGroupMembers.Except(current).ToList())
        {
            _loudnessGroupMembers.Remove(left);
            if (!LoudnessFor(left).On) _ = ClearLoudnessAsync(left, LoudnessFor(left));
        }
        foreach (string member in current)
        {
            bool joined = _loudnessGroupMembers.Add(member);
            if (!joined && !reapply) continue;
            if (!joined && _loudnessLastVolume.TryGetValue(member, out int volume)) RequestLoudness(member, volume, settle: true);
            else
            {
                _loudnessTargets.Remove(member);
                RequestLoudness(member, null);
            }
        }
        StartLoudnessWatch();
    }

    internal bool LoudnessAccepted
    {
        get => _loudnessAccepted;
        set
        {
            if (_loudnessAccepted == value) return;
            _loudnessAccepted = value;
            SaveConfig();
            StartLoudnessWatch();
            foreach (var device in _knownDevices.Where(d => LoudnessActive(d.Ip)).ToList()) RequestLoudness(device.Ip, null);
        }
    }

    internal string LoudnessStatus(string ip) => _loudnessStatus.GetValueOrDefault(ip) ?? string.Empty;

    internal static (double Bass, double Treble, double Deep) LoudnessGains(int volume, LoudnessSettings settings) =>
        LoudnessGainsBelow(settings.Fixed ? Math.Clamp(settings.Level, 0, LoudnessMaxLevel) : (settings.Reference - volume) * LoudnessDbPerStep, settings);

    internal static (double Bass, double Treble, double Deep) LoudnessGainsBelow(double below, LoudnessSettings settings)
    {
        below = LoudnessEffectiveBelow(below, settings);
        const double scale = 1;
        static double Half(double value) => Math.Round(value * 2, MidpointRounding.AwayFromZero) / 2;
        if (settings.Iso)
        {
            var (isoBass, isoTreble, isoDeep) = IsoShelfGains(below, settings, scale);
            return (Half(isoBass), Half(isoTreble), Half(isoDeep));
        }
        double deep = settings.DeepBass ? Math.Min(LoudnessMaxDeep, below * LoudnessDeepPerDb * scale) : 0;
        return (Half(Math.Min(LoudnessMaxBass, below * LoudnessBassPerDb * scale)), Half(Math.Min(LoudnessMaxTreble, below * LoudnessTreblePerDb * scale)), Half(deep));
    }

    internal static double LoudnessEffectiveBelow(double below, LoudnessSettings settings) =>
        Math.Max(0, settings.Measured ? below - LoudnessMusicOffset(settings) : below);

    internal static double LoudnessMusicOffset(LoudnessSettings settings) => settings.MusicLevel + settings.ReferenceSpl - LoudnessFilmReferenceSpl;

    internal const int LoudnessByEarReferenceSpl = 80;

    internal static int LoudnessReferenceSplOf(LoudnessSettings settings) => settings.Measured ? settings.ReferenceSpl : LoudnessByEarReferenceSpl;

    internal static int MusicLevelForStrength(int strength) => strength >= 100 ? 0 : strength >= 80 ? 5 : strength >= 60 ? 10 : 15;

    internal static LoudnessBandSet LoudnessBands(int volume, LoudnessSettings settings)
    {
        var (bass, treble, deep) = LoudnessGains(volume, settings);
        return LoudnessBands(bass, treble, deep, settings);
    }

    internal static LoudnessBandSet LoudnessBands(double bass, double treble, double deep, LoudnessSettings settings)
    {
        var high = new PeqBand(PeqFilter.HighShelf, settings.TrebleFrequency, LoudnessTrebleQ, treble);
        var low = settings.CutMids
            ? new PeqBand(PeqFilter.HighShelf, BassFrequencyOf(settings), BassQOf(settings), 0 - bass)
            : new PeqBand(PeqFilter.LowShelf, BassFrequencyOf(settings), BassQOf(settings), bass);
        PeqBand? deepBand = !settings.DeepBass ? null
            : settings.CutMids ? new PeqBand(PeqFilter.HighShelf, DeepFrequencyOf(settings), LoudnessDeepQ, 0 - deep)
            : new PeqBand(PeqFilter.LowShelf, DeepFrequencyOf(settings), LoudnessDeepQ, deep);
        return new LoudnessBandSet(low, high, deepBand);
    }

    private static LoudnessBandSet FlatLoudnessBands(LoudnessSettings settings) =>
        new(new PeqBand(PeqFilter.LowShelf, BassFrequencyOf(settings), BassQOf(settings), 0), new PeqBand(PeqFilter.HighShelf, settings.TrebleFrequency, LoudnessTrebleQ, 0),
            settings.DeepBass ? new PeqBand(PeqFilter.LowShelf, DeepFrequencyOf(settings), LoudnessDeepQ, 0) : null);

    internal static int BassFrequencyOf(LoudnessSettings settings) =>
        settings.KeepClear ? Math.Min(settings.BassFrequency, LoudnessClearBassFrequency) : settings.BassFrequency;

    private static double BassQOf(LoudnessSettings settings) => settings.KeepClear ? LoudnessClearBassQ : LoudnessBassQ;

    internal static int SpeakerLowOf(LoudnessSettings settings) => settings.LimitToSpeakers ? Math.Max(LoudnessMinSpeakerLow, settings.SpeakerLow) : LoudnessMinSpeakerLow;

    internal static int DeepFrequencyOf(LoudnessSettings settings) => Math.Max(settings.DeepFrequency, SpeakerLowOf(settings));

    internal static (double Bass, double Treble, double Deep, bool Limited) LimitBoost(double bass, double treble, double deep, double attenuation)
    {
        double room = Math.Max(0, attenuation - LoudnessClipMargin);
        double peak = Math.Max(bass + deep, treble);
        if (peak <= room) return (bass, treble, deep, false);
        double factor = peak <= 0 ? 0 : room / peak;
        static double Down(double value) => Math.Floor(value * 2) / 2;
        return (Down(bass * factor), Down(treble * factor), Down(deep * factor), true);
    }

    internal static double InputLevelOf(LoudnessSettings settings, string source)
    {
        foreach (string part in settings.InputLevels.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = part.LastIndexOf(':');
            if (colon > 0 && part[..colon].Equals(source, StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(part[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int db))
                return Math.Clamp(db, -LoudnessMaxInputLevel, LoudnessMaxInputLevel);
        }
        return 0;
    }

    internal static string WithInputLevel(string levels, string source, int db)
    {
        var kept = levels.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => p.LastIndexOf(':') is int colon && colon > 0 && !p[..colon].Equals(source, StringComparison.OrdinalIgnoreCase)).ToList();
        if (db != 0 && source.Length > 0 && !source.Contains(';') && !source.Contains('\u0001') && !source.Contains('\u0002'))
            kept.Add(string.Create(CultureInfo.InvariantCulture, $"{source}:{Math.Clamp(db, -LoudnessMaxInputLevel, LoudnessMaxInputLevel)}"));
        return string.Join(';', kept.OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
    }

    internal static int[] LoudnessBandIndices(LoudnessSettings settings) =>
        settings.DeepBass ? [settings.BassBand - 1, settings.TrebleBand - 1, settings.DeepBand - 1] : [settings.BassBand - 1, settings.TrebleBand - 1];

    private static List<(int Index, PeqBand Band)> LoudnessWrites(int bass, int treble, int deep, LoudnessBandSet set)
    {
        var writes = new List<(int, PeqBand)> { (bass, set.Low), (treble, set.High) };
        if (deep >= 0 && set.Deep is { } band) writes.Add((deep, band));
        return writes;
    }

    internal static string LoudnessEffect(double bass, double treble, bool cutMids) => LoudnessEffect(bass, treble, 0, cutMids, false);

    internal static string LoudnessEffect(double bass, double treble, double deep, bool cutMids, bool deepBand) => (deepBand, cutMids) switch
    {
        (false, true) => $"bass 0 dB, mids {Signed(0 - bass)} dB, treble {Signed(treble - bass)} dB",
        (false, false) => $"bass {Signed(bass)} dB, treble {Signed(treble)} dB",
        (true, true) => $"deep bass 0 dB, bass {Signed(0 - deep)} dB, mids {Signed(0 - deep - bass)} dB, treble {Signed(treble - deep - bass)} dB",
        _ => $"deep bass {Signed(deep + bass)} dB, bass {Signed(bass)} dB, treble {Signed(treble)} dB"
    };

    private void ToggleDynamicEq(string? device = null)
    {
        string ip = device ?? _deviceIp;
        if (ip.Length == 0) return;
        if (!_loudnessAccepted)
        {
            Notify("Open the Dynamic-EQ page and press \"I understand\" first");
            return;
        }
        var settings = LoudnessFor(ip);
        SetLoudness(ip, settings with { On = !settings.On });
        _settingsWindow?.OnLoudnessToggled(ip);
        Notify($"Dynamic-EQ {(settings.On ? "off" : "on")}  ·  {DeviceNameOf(ip)}");
    }

    internal void SetLoudness(string ip, LoudnessSettings settings)
    {
        var old = LoudnessFor(ip);
        _loudness[LoudnessKey(ip)] = settings;
        SaveConfig();
        StartLoudnessWatch();
        SyncGroupLoudness(reapply: old.Group || settings.Group);
        if (!settings.On)
        {
            if (old.On && LoudnessGroupLeader(ip) == null) _ = ClearLoudnessAsync(ip, old);
            else if (old.On) RequestLoudness(ip, null);
            return;
        }
        if (old.On && (old.BassBand != settings.BassBand || old.TrebleBand != settings.TrebleBand || old.UseRoomFit != settings.UseRoomFit ||
                       old.RoomFitBass != settings.RoomFitBass || old.RoomFitTreble != settings.RoomFitTreble ||
                       old.DeepBass != settings.DeepBass || old.DeepBand != settings.DeepBand || old.RoomFitDeep != settings.RoomFitDeep))
            _ = ClearLoudnessAsync(ip, old, settings);
        else if (old.On && _loudnessLastVolume.TryGetValue(ip, out int volume)) RequestLoudness(ip, volume, settle: true);
        else
        {
            _loudnessTargets.Remove(ip);
            RequestLoudness(ip, null);
        }
    }

    private void StartLoudnessWatch()
    {
        if (!_loudnessWatchHooked)
        {
            _loudnessWatchHooked = true;
            _loudnessWatch.Tick += async (_, _) => await WatchLoudnessAsync();
        }
        bool any = _knownDevices.Any(d => LoudnessActive(d.Ip));
        if (any && !_loudnessWatch.IsEnabled) _loudnessWatch.Start();
        else if (!any) _loudnessWatch.Stop();
    }

    private async Task WatchLoudnessAsync()
    {
        SyncGroupLoudness();
        foreach (var device in _knownDevices.Where(d => LoudnessActive(d.Ip)).ToList())
        {
            string? status = await SendToDeviceAsync(device.Ip, "getPlayerStatus");
            if (!int.TryParse(JsonField(status, "vol"), out int volume) || !int.TryParse(JsonField(status, "mode"), out int mode)) continue;
            bool known = _loudnessSeen.TryGetValue(device.Ip, out var seen);
            _loudnessSeen[device.Ip] = (volume, mode);
            if (known && seen.Mode != mode) _loudnessTargets.Remove(device.Ip);
            if (!known || seen != (volume, mode) || !_loudnessTargets.ContainsKey(device.Ip) || EffectiveLoudness(device.Ip).UseRoomFit)
                RequestLoudness(device.Ip, volume);
        }
    }

    internal void NoteVolumeForLoudness(string ip, int volume) => Dispatcher.UIThread.Post(() =>
    {
        if (IsOtherDevice(ip)) return;
        _loudnessOwnChange[ip] = DateTime.UtcNow;
        NoteLoudnessDirection(ip, volume);
        RequestLoudness(ip, volume, settle: true, VolumeSettle(ip, volume));
    });

    private void NoteLoudnessDirection(string ip, int volume)
    {
        int? before = _loudnessWanted.TryGetValue(ip, out int wanted) ? wanted : _loudnessLastVolume.TryGetValue(ip, out int last) ? last : null;
        if (before is int previous && volume > previous) _loudnessUrgent.Add(ip);
        else _loudnessUrgent.Remove(ip);
    }

    private TimeSpan VolumeSettle(string ip, int volume)
    {
        int? before = _loudnessWanted.TryGetValue(ip, out int wanted) ? wanted : _loudnessLastVolume.TryGetValue(ip, out int last) ? last : null;
        var settings = EffectiveLoudness(ip);
        int tenths = before is int previous && volume < previous ? settings.DownDelay : settings.UpDelay;
        return TimeSpan.FromMilliseconds(Math.Clamp(tenths, LoudnessMinDelay, LoudnessMaxDelay) * 100);
    }

    private void LoudnessEqEvent(string ip)
    {
        if (_loudnessLastWrite.TryGetValue(ip, out var written) && DateTime.UtcNow - written < LoudnessWriteEcho) return;
        if (!_loudnessTargets.Remove(ip)) return;
        RequestLoudness(ip, null, settle: true);
    }

    private void LoudnessVolumeEvent(string ip, int volume)
    {
        if (_loudnessOwnChange.TryGetValue(ip, out var own) && DateTime.UtcNow - own < LoudnessOwnEcho) return;
        NoteLoudnessDirection(ip, volume);
        RequestLoudness(ip, volume, settle: true, VolumeSettle(ip, volume));
    }

    private void RequestLoudness(string ip, int? volume, bool settle = false, TimeSpan? wait = null)
    {
        if (!LoudnessActive(ip)) return;
        if (volume is int known) _loudnessWanted[ip] = known;
        else _loudnessWanted.Remove(ip);
        int version = _loudnessVersion[ip] = _loudnessVersion.GetValueOrDefault(ip) + 1;
        if (settle)
        {
            DispatcherTimer.RunOnce(() => { if (_loudnessVersion.GetValueOrDefault(ip) == version) StartLoudness(ip); }, wait ?? LoudnessSettle);
            return;
        }
        StartLoudness(ip);
    }

    private void StartLoudness(string ip)
    {
        if (_loudnessRunning.Contains(ip))
        {
            _loudnessAgain.Add(ip);
            return;
        }
        _ = ApplyLoudnessAsync(ip);
    }

    private void SetLoudnessStatus(string ip, string text)
    {
        if (_loudnessStatus.GetValueOrDefault(ip) == text) return;
        _loudnessStatus[ip] = text;
        _settingsWindow?.OnLoudnessChanged(ip);
    }

    private async Task<(string Source, PeqState Peq, EqSourceMode? Mode, bool TurnedOn)?> LoudnessTargetAsync(string ip)
    {
        var eq = await GetEqStateAsync(ip);
        string source = eq?.Source ?? string.Empty;
        if (source.Length == 0)
        {
            SetLoudnessStatus(ip, "This device doesn't report which input is playing, so Dynamic-EQ can't be applied.");
            return null;
        }
        var modes = await GetEqSourceModesAsync(ip);
        var mode = modes?.FirstOrDefault(m => m.Source == source);
        bool turnOn = mode is not { Enabled: true } || mode.PluginUri != PeqPlugin;
        if (turnOn && !await SetEqTypeAsync(ip, source, PeqPlugin))
        {
            SetLoudnessStatus(ip, $"The device didn't turn on PEQ for {InputName(ip, source)}, which Dynamic-EQ needs.");
            return null;
        }
        if (await GetPeqStateAsync(ip, source) is not { } peq)
        {
            SetLoudnessStatus(ip, "The device didn't answer. Check that it's switched on and reachable.");
            return null;
        }
        return (source, peq, mode, turnOn);
    }

    private async Task<LoudnessTarget?> CachedLoudnessTargetAsync(string ip, LoudnessSettings settings)
    {
        if (!settings.UseRoomFit && _loudnessTargets.TryGetValue(ip, out var cached)) return cached;
        if (settings.UseRoomFit && await RoomFitLoudnessTargetAsync(ip, settings) is { } roomFit)
        {
            _loudnessTargets[ip] = roomFit;
            return roomFit;
        }
        if (await LoudnessTargetAsync(ip) is not { } found)
        {
            _loudnessTargets.Remove(ip);
            return null;
        }
        var peq = found.Peq;
        DropOutdatedPeq(ip, found.Source, peq, settings);
        if (found.TurnedOn && !HasSavedPeq(ip, found.Source))
        {
            RememberWholePeq(ip, found.Source, peq, found.Mode);
            await SaveConfigNowAsync();
            if (await FlattenPeqAsync(ip, found.Source, peq) is { } flat) peq = flat;
        }
        var bands = peq.Split ? peq.Left : peq.Stereo;
        int bass = settings.BassBand - 1, treble = settings.TrebleBand - 1, deep = settings.DeepBass ? settings.DeepBand - 1 : -1;
        if (bands.Length <= Math.Max(Math.Max(bass, treble), deep)) return null;
        if (RememberPeq(ip, found.Source, peq, found.Mode, settings)) await SaveConfigNowAsync();
        var target = new LoudnessTarget(found.Source, peq.Split, bands[bass], bands[treble], deep >= 0 ? bands[deep] : null);
        _loudnessTargets[ip] = target;
        return target;
    }

    private static bool SameBand(PeqBand a, PeqBand b) =>
        a.Filter == b.Filter && Math.Abs(a.Frequency - b.Frequency) < 0.5 && Math.Abs(a.Q - b.Q) < 0.01 && Math.Abs(a.Gain - b.Gain) < 0.05;

    private async Task<bool> WriteLoudnessBandsAsync(string ip, string source, bool split, LoudnessSettings settings, LoudnessBandSet set)
    {
        if (IsRoomFitTarget(source)) return await WriteRoomFitLoudnessAsync(ip, split, settings, set).ConfigureAwait(false);
        var writes = LoudnessWrites(settings.BassBand - 1, settings.TrebleBand - 1, settings.DeepBass ? settings.DeepBand - 1 : -1, set);
        bool ok = true;
        foreach (int channel in split ? new[] { 1, 2 } : [0])
            ok &= await SetPeqBandsAsync(ip, source, split, channel, writes).ConfigureAwait(false);
        return ok;
    }

    private static bool LoudnessBandsMatch(LoudnessTarget target, LoudnessBandSet set) =>
        SameBand(target.Low, set.Low) && SameBand(target.High, set.High) &&
        (set.Deep is not { } deep || target.Deep is { } current && SameBand(current, deep));

    private async Task ApplyLoudnessAsync(string ip)
    {
        BackgroundEqWrite.Value = true;
        if (!_loudnessRunning.Add(ip))
        {
            _loudnessAgain.Add(ip);
            return;
        }
        try
        {
            do
            {
                _loudnessAgain.Remove(ip);
                var settings = EffectiveLoudness(ip);
                if (!LoudnessActive(ip)) return;
                var gap = _loudnessUrgent.Remove(ip) ? LoudnessUrgentGap : LoudnessMinGap;
                if (_loudnessLastWrite.TryGetValue(ip, out var lastWrite) && DateTime.UtcNow - lastWrite < gap)
                    await Task.Delay(gap - (DateTime.UtcNow - lastWrite));
                int volume;
                if (_loudnessWanted.Remove(ip, out int wanted)) volume = wanted;
                else if (await GetDeviceVolumeAsync(ip) is { } read) volume = read.Volume;
                else
                {
                    SetLoudnessStatus(ip, "The device didn't answer. Check that it's switched on and reachable.");
                    continue;
                }
                _loudnessLastVolume[ip] = volume;
                if (await CachedLoudnessTargetAsync(ip, settings) is not { } target) continue;
                double? attenuation = settings.Fixed && settings.CutMids ? null : await KnownOrReadAttenuationAsync(ip, volume);
                double below = settings.Fixed ? Math.Clamp(settings.Level, 0, LoudnessMaxLevel) : LoudnessBelowDb(ip, volume, attenuation, settings);
                if (settings.InputLevels.Length > 0)
                {
                    string input = IsRoomFitTarget(target.Source) ? (await GetEqStateAsync(ip))?.Source ?? string.Empty : target.Source;
                    below -= InputLevelOf(settings, input);
                }
                var (bass, treble, deep) = LoudnessGainsBelow(below, settings);
                bool limited = false;
                if (!settings.CutMids && attenuation is double room) (bass, treble, deep, limited) = LimitBoost(bass, treble, deep, room);
                var set = LoudnessBands(bass, treble, deep, settings);
                if (!_loudnessSources.TryGetValue(ip, out var sources)) _loudnessSources[ip] = sources = [];
                sources.Add(target.Source);
                bool ok = true;
                if (!LoudnessBandsMatch(target, set))
                {
                    _loudnessLastWrite[ip] = DateTime.UtcNow;
                    ok = await WriteLoudnessBandsAsync(ip, target.Source, target.Split, settings, set);
                    if (ok)
                    {
                        _loudnessTargets[ip] = target with { Low = set.Low, High = set.High, Deep = set.Deep };
                        NoteLoudnessWritten(ip, target.Source, IsRoomFitTarget(target.Source) ? RoomFitAsPeq(settings) : settings, set);
                    }
                    else _loudnessTargets.Remove(ip);
                    EqualizerChangedBehindPage(ip);
                }
                SetLoudnessStatus(ip, ok
                    ? $"{(settings.Fixed ? "Fixed level" : $"Volume {volume}{(attenuation != null && !settings.Fixed ? (below >= 0 ? string.Create(CultureInfo.InvariantCulture, $" ({below:0.#} dB below the reference)") : string.Create(CultureInfo.InvariantCulture, $" ({-below:0.#} dB above the reference)")) : string.Empty)}")} on {LoudnessTargetName(ip, target.Source)}: {LoudnessEffect(bass, treble, deep, settings.CutMids, settings.DeepBass)}{(limited ? " · limited to avoid clipping" : string.Empty)}"
                    : "The device didn't accept the Dynamic-EQ bands.");
            } while (_loudnessAgain.Contains(ip));
        }
        finally
        {
            _loudnessRunning.Remove(ip);
        }
    }

    private static string Signed(double value) => (value > 0 ? "+" : "") + value.ToString("0.#", CultureInfo.InvariantCulture);

    private async Task ClearLoudnessAsync(string ip, LoudnessSettings old, LoudnessSettings? next = null)
    {
        BackgroundEqWrite.Value = true;
        _loudnessTargets.Remove(ip);
        var sources = _loudnessSources.GetValueOrDefault(ip)?.ToList() ?? [];
        if (!old.UseRoomFit && (await GetEqStateAsync(ip))?.Source is { Length: > 0 } playing && !sources.Contains(playing)) sources.Add(playing);
        sources.AddRange(await UnrestoredSourcesAsync(ip, old, sources));
        var modes = next == null ? await GetEqSourceModesAsync(ip) : null;
        bool restore = LoudnessFor(ip).RestorePeq;
        int[] oldBands = LoudnessBandIndices(old);
        foreach (string source in sources)
        {
            if (IsRoomFitTarget(source))
            {
                await RestoreRoomFitAsync(ip, old, bandsOnly: next is { UseRoomFit: true });
                continue;
            }
            if (restore && HasSavedPeq(ip, source) && await RestoreSavedPeqAsync(ip, source, next == null ? null : oldBands)) continue;
            if (next == null) ForgetSavedPeq(ip, source);
            if (await GetPeqStateAsync(ip, source) is not { } peq) continue;
            await WriteLoudnessBandsAsync(ip, source, peq.Split, old, FlatLoudnessBands(old));
            if (next == null && modes?.FirstOrDefault(m => m.Source == source) is { Enabled: true, PluginUri: PeqPlugin })
                await TurnEqOffAsync(ip, source, PeqPlugin);
        }
        _loudnessSources.Remove(ip);
        _loudnessTargets.Remove(ip);
        SaveConfig();
        EqualizerChangedBehindPage(ip);
        if (next == null)
        {
            SetLoudnessStatus(ip, string.Empty);
            StartLoudnessWatch();
        }
        else RequestLoudness(ip, null);
    }

    private bool _loudnessExitDone;

    private void FinishLoudnessForExit()
    {
        if (_loudnessExitDone) return;
        _loudnessExitDone = true;
        try { ResetLoudnessOnExitAsync().Wait(LoudnessExitWait); }
        catch (AggregateException) { }
        SaveConfig();
        FlushConfig();
    }

    private Task ResetLoudnessOnExitAsync() =>
        Task.WhenAll(_knownDevices.Where(d => LoudnessActive(d.Ip)).Select(d => ResetLoudnessBandsAsync(d.Ip, EffectiveLoudness(d.Ip),
            _loudnessSources.GetValueOrDefault(d.Ip)?.ToList() ?? [], _loudnessTargets.GetValueOrDefault(d.Ip))).ToList());

    private async Task ResetLoudnessBandsAsync(string ip, LoudnessSettings settings, List<string> sources, LoudnessTarget? target)
    {
        BackgroundEqWrite.Value = true;
        if (target != null && !sources.Contains(target.Source)) sources.Add(target.Source);
        if (sources.Count == 0 && !settings.UseRoomFit && (await GetEqStateAsync(ip).ConfigureAwait(false))?.Source is { Length: > 0 } playing) sources.Add(playing);
        sources.AddRange(await UnrestoredSourcesAsync(ip, settings, sources).ConfigureAwait(false));
        var flat = FlatLoudnessBands(settings);
        bool restore = LoudnessFor(ip).RestorePeq;
        foreach (string source in sources)
        {
            if (IsRoomFitTarget(source))
            {
                await RestoreRoomFitAsync(ip, settings).ConfigureAwait(false);
                continue;
            }
            if (restore && HasSavedPeq(ip, source) && await RestoreSavedPeqAsync(ip, source).ConfigureAwait(false)) continue;
            bool split = target?.Source == source ? target.Split : (await GetPeqStateAsync(ip, source).ConfigureAwait(false))?.Split ?? false;
            if (await WriteLoudnessBandsAsync(ip, source, split, settings, flat).ConfigureAwait(false) && !restore) ForgetSavedPeq(ip, source);
        }
    }

    private string SerializeLoudnessSettings() => string.Join('\u0002', _loudness.Select(entry => string.Join('\u0001', entry.Key,
        entry.Value.On ? "1" : "0", entry.Value.Reference, entry.Value.Strength, entry.Value.BassBand, entry.Value.TrebleBand,
        entry.Value.Fixed ? "1" : "0", entry.Value.Level, entry.Value.CutMids ? "1" : "0", entry.Value.Group ? "1" : "0",
        string.Empty, entry.Value.UpDelay, entry.Value.DownDelay, entry.Value.RestorePeq ? "1" : "0",
        entry.Value.BassFrequency, entry.Value.TrebleFrequency, entry.Value.Iso ? "1" : "0", entry.Value.ReferenceSpl, entry.Value.UseRoomFit ? "1" : "0",
        entry.Value.RoomFitBass, entry.Value.RoomFitTreble, entry.Value.DeepBass ? "1" : "0", entry.Value.DeepBand, entry.Value.DeepFrequency,
        entry.Value.RoomFitDeep, entry.Value.SpeakerLow, entry.Value.InputLevels, entry.Value.KeepClear ? "1" : "0",
        entry.Value.MusicLevel, "0", entry.Value.Measured ? "1" : "0", entry.Value.LimitToSpeakers ? "1" : "0")));

    private void ParseLoudnessSettings(string value)
    {
        _loudness.Clear();
        foreach (string entry in value.Split('\u0002', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = entry.Split('\u0001');
            if (parts.Length is not (6 or 9 or 10 or 11 or 13 or 14 or 16 or 18 or 19 or 21 or 25 or 27 or 28 or 30 or 31 or 32) || parts[0].Length == 0) continue;
            int Part(int index, int fallback, int min, int max) =>
                int.TryParse(parts[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? Math.Clamp(n, min, max) : fallback;
            var d = LoudnessSettings.Default;
            var settings = new LoudnessSettings(parts[1] == "1", Part(2, d.Reference, LoudnessMinReference, 100),
                Part(3, d.Strength, LoudnessMinStrength, LoudnessMaxStrength), Part(4, d.BassBand, 1, PeqBandCount), Part(5, d.TrebleBand, 1, PeqBandCount));
            settings = parts.Length >= 9
                ? settings with { Fixed = parts[6] == "1", Level = Part(7, d.Level, 0, LoudnessMaxLevel), CutMids = parts[8] == "1", Group = parts.Length >= 10 && parts[9] == "1",
                    UpDelay = parts.Length >= 13 ? Part(11, d.UpDelay, LoudnessMinDelay, LoudnessMaxDelay) : d.UpDelay,
                    DownDelay = parts.Length >= 13 ? Part(12, d.DownDelay, LoudnessMinDelay, LoudnessMaxDelay) : d.DownDelay,
                    RestorePeq = parts.Length < 14 || parts[13] == "1",
                    BassFrequency = parts.Length >= 16 ? Part(14, d.BassFrequency, LoudnessMinBassFrequency, LoudnessMaxBassFrequency) : d.BassFrequency,
                    TrebleFrequency = parts.Length >= 16 ? Part(15, d.TrebleFrequency, LoudnessMinTrebleFrequency, LoudnessMaxTrebleFrequency) : d.TrebleFrequency,
                    Iso = parts.Length >= 18 && parts[16] == "1",
                    ReferenceSpl = parts.Length >= 18 ? Part(17, d.ReferenceSpl, LoudnessMinReferenceSpl, LoudnessMaxReferenceSpl) : d.ReferenceSpl,
                    UseRoomFit = parts.Length >= 19 && parts[18] == "1",
                    RoomFitBass = parts.Length >= 21 ? Part(19, d.RoomFitBass, 1, RoomFitUsableBands) : d.RoomFitBass,
                    RoomFitTreble = parts.Length >= 21 ? Part(20, d.RoomFitTreble, 1, RoomFitUsableBands) : d.RoomFitTreble,
                    DeepBass = parts.Length >= 25 && parts[21] == "1",
                    DeepBand = parts.Length >= 25 ? Part(22, d.DeepBand, 1, PeqBandCount) : d.DeepBand,
                    DeepFrequency = parts.Length >= 25 ? Part(23, d.DeepFrequency, LoudnessMinDeepFrequency, LoudnessMaxDeepFrequency) : d.DeepFrequency,
                    RoomFitDeep = parts.Length >= 25 ? Part(24, d.RoomFitDeep, 1, RoomFitUsableBands) : d.RoomFitDeep,
                    SpeakerLow = parts.Length >= 27 ? Part(25, d.SpeakerLow, LoudnessMinSpeakerLow, LoudnessMaxSpeakerLow) : d.SpeakerLow,
                    InputLevels = parts.Length >= 27 ? parts[26] : d.InputLevels,
                    KeepClear = parts.Length >= 28 && parts[27] == "1" }
                : settings with { CutMids = d.CutMids };
            settings = parts.Length >= 30
                ? settings with { MusicLevel = Part(28, d.MusicLevel, 0, LoudnessMaxMusicLevel), Measured = parts.Length >= 31 ? parts[30] == "1" : parts[29] != "1" }
                : settings with { MusicLevel = MusicLevelForStrength(settings.Strength), Measured = false };
            if (parts.Length >= 32) settings = settings with { LimitToSpeakers = parts[31] != "0" };
            if (settings.BassBand == settings.TrebleBand) settings = settings with { BassBand = d.BassBand, TrebleBand = d.TrebleBand };
            if (settings.RoomFitBass == settings.RoomFitTreble) settings = settings with { RoomFitBass = d.RoomFitBass, RoomFitTreble = d.RoomFitTreble };
            _loudness[parts[0]] = WithFreeDeepBand(settings);
        }
    }
}
