using System.Globalization;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed class SavedPeq
    {
        public string Plugin = string.Empty;
        public bool Enabled;
        public bool Split;
        public readonly Dictionary<int, PeqBand[]> Bands = new();
    }

    private readonly Dictionary<string, SavedPeq> _loudnessSaved = new();
    private readonly Dictionary<string, PeqBand> _loudnessWritten = new();
    private readonly HashSet<string> _loudnessUnverified = [];
    private readonly Lock _loudnessSavedLock = new();

    private string SavedPeqKey(string ip, string source) => $"{LoudnessKey(ip)}\n{source}";

    private static PeqBand[] ChannelBands(PeqState peq, int index) =>
        peq.Split ? [peq.Left[index], peq.Right[index]] : [peq.Stereo[index]];

    private bool RememberPeq(string ip, string source, PeqState peq, EqSourceMode? mode, LoudnessSettings settings)
    {
        string key = SavedPeqKey(ip, source);
        lock (_loudnessSavedLock) return RememberPeqLocked(key, peq, mode, settings);
    }

    private bool RememberPeqLocked(string key, PeqState peq, EqSourceMode? mode, LoudnessSettings settings)
    {
        bool changed = false;
        if (!_loudnessSaved.TryGetValue(key, out var saved))
        {
            saved = new SavedPeq { Plugin = mode?.PluginUri ?? string.Empty, Enabled = mode?.Enabled ?? false, Split = peq.Split };
            _loudnessSaved[key] = saved;
            changed = true;
        }
        else if (saved.Split != peq.Split)
        {
            saved.Split = peq.Split;
            saved.Bands.Clear();
            changed = true;
        }
        foreach (int index in LoudnessBandIndices(settings))
        {
            var current = ChannelBands(peq, index);
            bool ownedByUser = !saved.Bands.ContainsKey(index) ||
                               _loudnessWritten.TryGetValue($"{key}\n{index}", out var written) && !SameBand(current[0], written);
            if (!ownedByUser) continue;
            saved.Bands[index] = current;
            changed = true;
        }
        return changed;
    }

    private void RememberWholePeq(string ip, string source, PeqState peq, EqSourceMode? mode)
    {
        string key = SavedPeqKey(ip, source);
        var saved = new SavedPeq { Plugin = mode?.PluginUri ?? string.Empty, Enabled = mode?.Enabled ?? false, Split = peq.Split };
        int count = (peq.Split ? peq.Left : peq.Stereo).Length;
        for (int i = 0; i < count; i++) saved.Bands[i] = ChannelBands(peq, i);
        lock (_loudnessSavedLock) _loudnessSaved[key] = saved;
    }

    internal static bool HoldsLoudnessBands(PeqBand[] bands, LoudnessSettings settings, int savedBands)
    {
        static bool Shelf(PeqBand band, double frequency, double q) =>
            band.Filter is PeqFilter.LowShelf or PeqFilter.HighShelf && Math.Abs(band.Frequency - frequency) < 0.5 && Math.Abs(band.Q - q) < 0.01;
        int[] used = LoudnessBandIndices(settings);
        if (used.Any(i => i >= bands.Length)) return false;
        if (Shelf(bands[used[0]], BassFrequencyOf(settings), BassQOf(settings)) || Shelf(bands[used[1]], settings.TrebleFrequency, LoudnessTrebleQ) ||
            used.Length > 2 && Shelf(bands[used[2]], DeepFrequencyOf(settings), LoudnessDeepQ)) return true;
        return savedBands > used.Length && Enumerable.Range(0, bands.Length).Except(used)
            .All(i => i < PeqDefaults.Length && SameBand(bands[i], PeqDefaults[i]) || SameBand(bands[i], FlatRoomFitBand(i)));
    }

    private void DropOutdatedPeq(string ip, string source, PeqState peq, LoudnessSettings settings)
    {
        string key = SavedPeqKey(ip, source);
        lock (_loudnessSavedLock)
        {
            if (!_loudnessUnverified.Remove(key) || !_loudnessSaved.TryGetValue(key, out var saved)) return;
            if (!HoldsLoudnessBands(peq.Split ? peq.Left : peq.Stereo, settings, saved.Bands.Count)) _loudnessSaved.Remove(key);
        }
    }

    private async Task<List<string>> UnrestoredSourcesAsync(string ip, LoudnessSettings settings, List<string> known)
    {
        string start = SavedPeqKey(ip, string.Empty);
        List<string> others;
        lock (_loudnessSavedLock)
            others = _loudnessSaved.Keys.Where(key => key.StartsWith(start, StringComparison.Ordinal)).Select(key => key[start.Length..]).Except(known).ToList();
        var found = new List<string>();
        foreach (string source in others)
        {
            bool unverified;
            lock (_loudnessSavedLock) unverified = _loudnessUnverified.Contains(start + source);
            if (unverified)
            {
                bool roomFit = IsRoomFitTarget(source);
                var peq = !roomFit ? await GetPeqStateAsync(ip, source).ConfigureAwait(false)
                    : await RoomFitLiveAsync(ip).ConfigureAwait(false) is { } live ? RoomFitPeq(live) : null;
                if (peq == null) continue;
                DropOutdatedPeq(ip, source, peq, roomFit ? RoomFitAsPeq(settings) : settings);
            }
            if (HasSavedPeq(ip, source)) found.Add(source);
        }
        return found;
    }

    private async Task<PeqState?> FlattenPeqAsync(string ip, string source, PeqState peq)
    {
        int count = (peq.Split ? peq.Left : peq.Stereo).Length;
        var flat = Enumerable.Range(0, count).Select(i => i < PeqDefaults.Length ? PeqDefaults[i] : new PeqBand(PeqFilter.Off, 1000, 1, 0)).ToArray();
        bool ok = true;
        foreach (int channel in peq.Split ? new[] { 1, 2 } : [0])
            ok &= await SetPeqBandsAsync(ip, source, peq.Split, channel, flat.Select((band, i) => (i, band))).ConfigureAwait(false);
        return ok ? peq with { Stereo = flat, Left = flat, Right = flat } : null;
    }

    private void NoteLoudnessWritten(string ip, string source, LoudnessSettings settings, LoudnessBandSet set)
    {
        string key = SavedPeqKey(ip, source);
        lock (_loudnessSavedLock)
            foreach (var (index, band) in LoudnessWrites(settings.BassBand - 1, settings.TrebleBand - 1, settings.DeepBass ? settings.DeepBand - 1 : -1, set))
                _loudnessWritten[$"{key}\n{index}"] = band;
    }

    private bool HasSavedPeq(string ip, string source)
    {
        string key = SavedPeqKey(ip, source);
        lock (_loudnessSavedLock) return _loudnessSaved.ContainsKey(key);
    }

    private void ForgetSavedPeq(string ip, string source)
    {
        string key = SavedPeqKey(ip, source);
        lock (_loudnessSavedLock) _loudnessSaved.Remove(key);
    }

    private async Task<bool> RestoreSavedPeqAsync(string ip, string source, IReadOnlyCollection<int>? onlyBands = null)
    {
        string key = SavedPeqKey(ip, source);
        SavedPeq? saved;
        List<int> indices;
        lock (_loudnessSavedLock)
        {
            if (!_loudnessSaved.TryGetValue(key, out saved)) return false;
            indices = (onlyBands ?? saved.Bands.Keys).Where(saved.Bands.ContainsKey).ToList();
        }
        bool ok = true;
        int[] channels = saved.Split ? [1, 2] : [0];
        for (int c = 0; c < channels.Length && indices.Count > 0; c++)
        {
            int channel = c;
            var bands = indices.Select(i => (i, saved.Bands[i][Math.Min(channel, saved.Bands[i].Length - 1)])).ToList();
            ok &= IsRoomFitTarget(source)
                ? await SetRoomFitBandsAsync(ip, saved.Split, channels[channel], bands, saved.Enabled ? _loudnessRoomFitProfile.GetValueOrDefault(ip) : null)
                    .ConfigureAwait(false)
                : await SetPeqBandsAsync(ip, source, saved.Split, channels[channel], bands).ConfigureAwait(false);
        }
        if (onlyBands == null && ok && IsRoomFitTarget(source))
        {
            if (!saved.Enabled) ok &= await SetRoomFitEnabledAsync(ip, false).ConfigureAwait(false);
        }
        else if (onlyBands == null && ok)
        {
            if (!saved.Enabled) ok &= await TurnEqOffAsync(ip, source, PeqPlugin).ConfigureAwait(false);
            else if (saved.Plugin.Length > 0 && saved.Plugin != PeqPlugin) ok &= await SetEqTypeAsync(ip, source, saved.Plugin).ConfigureAwait(false);
        }
        if (!ok) return false;
        lock (_loudnessSavedLock)
        {
            foreach (int index in indices) _loudnessWritten.Remove($"{key}\n{index}");
            if (onlyBands == null) _loudnessSaved.Remove(key);
            else foreach (int index in indices) saved.Bands.Remove(index);
        }
        return true;
    }

    private static string BandText(PeqBand band) => string.Join(',', ((int)band.Filter).ToString(CultureInfo.InvariantCulture),
        band.Frequency.ToString("R", CultureInfo.InvariantCulture), band.Q.ToString("R", CultureInfo.InvariantCulture), band.Gain.ToString("R", CultureInfo.InvariantCulture));

    private static PeqBand? ParseBandText(string text)
    {
        var parts = text.Split(',');
        if (parts.Length != 4 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int filter) ||
            !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double frequency) ||
            !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double q) ||
            !double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double gain) || !Enum.IsDefined(typeof(PeqFilter), filter)) return null;
        return new PeqBand((PeqFilter)filter, frequency, q, gain);
    }

    private string SerializeSavedPeq()
    {
        lock (_loudnessSavedLock)
            return string.Join('\u0002', _loudnessSaved.Select(entry => string.Join('\u0001',
                entry.Key.Replace('\n', '\u0003').Replace('\u0001', '\u0004'), entry.Value.Plugin, entry.Value.Enabled ? "1" : "0", entry.Value.Split ? "1" : "0",
                string.Join(';', entry.Value.Bands.Select(band => $"{band.Key}:{string.Join('|', band.Value.Select(BandText))}")))));
    }

    private void ParseSavedPeq(string value)
    {
        lock (_loudnessSavedLock) ParseSavedPeqLocked(value);
    }

    private void ParseSavedPeqLocked(string value)
    {
        _loudnessSaved.Clear();
        _loudnessUnverified.Clear();
        foreach (string entry in value.Split('\u0002', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = entry.Split('\u0001');
            if (parts.Length != 5 || parts[0].Length == 0) continue;
            var saved = new SavedPeq { Plugin = parts[1], Enabled = parts[2] == "1", Split = parts[3] == "1" };
            foreach (string band in parts[4].Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = band.IndexOf(':');
                if (colon <= 0 || !int.TryParse(band[..colon], NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) || index is < 0 or >= PeqBandCount) continue;
                var channels = band[(colon + 1)..].Split('|').Select(ParseBandText).ToList();
                if (channels.Count != (saved.Split ? 2 : 1) || channels.Any(c => c == null)) continue;
                saved.Bands[index] = channels.Select(c => c!.Value).ToArray();
            }
            string key = parts[0].Replace('\u0003', '\n').Replace('\u0004', '\u0001');
            _loudnessSaved[key] = saved;
            _loudnessUnverified.Add(key);
        }
    }
}
