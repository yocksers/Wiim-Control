using System.Globalization;
using System.Text.Json;

namespace WiimControl;

sealed partial class WiimController
{
    private readonly Dictionary<string, SortedDictionary<int, double>> _loudnessCurves = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _noAttenuation = new(StringComparer.OrdinalIgnoreCase);

    private SortedDictionary<int, double> LoudnessCurve(string ip)
    {
        string key = LoudnessKey(ip);
        if (!_loudnessCurves.TryGetValue(key, out var curve)) _loudnessCurves[key] = curve = new SortedDictionary<int, double>();
        return curve;
    }

    internal static double? ParseVolumeAttenuation(string? reply)
    {
        try
        {
            using var doc = JsonDocument.Parse(reply ?? string.Empty);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("VolumeAttenuation", out var value) &&
                   value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double db) && db >= 0 ? db : null;
        }
        catch (JsonException) { return null; }
    }

    private const double CurveSlack = 0.5;
    private const double ReadingsAgree = 0.1;

    private async Task<double?> ReadAttenuationAsync(string ip, int volume)
    {
        if ((await GetDeviceVolumeAsync(ip))?.Volume != volume) return null;
        string? first = await SendToDeviceAsync(ip, "EQGetHeadroom");
        if (ParseVolumeAttenuation(first) is not double attenuation)
        {
            if (first != null) _noAttenuation.Add(LoudnessKey(ip));
            return null;
        }
        if (ParseVolumeAttenuation(await SendToDeviceAsync(ip, "EQGetHeadroom")) is not double second || Math.Abs(second - attenuation) > ReadingsAgree) return null;
        if ((await GetDeviceVolumeAsync(ip))?.Volume != volume) return null;
        var curve = LoudnessCurve(ip);
        if (!curve.TryGetValue(volume, out double known) || Math.Abs(known - attenuation) > 0.01)
        {
            curve[volume] = attenuation;
            CleanLoudnessCurve(curve);
            SaveConfig();
        }
        return curve.TryGetValue(volume, out double kept) ? kept : null;
    }

    internal static bool CleanLoudnessCurve(SortedDictionary<int, double> curve)
    {
        var points = curve.ToList();
        int n = points.Count;
        if (n < 3) return false;
        var length = new int[n];
        var previous = new int[n];
        int best = 0;
        for (int i = 0; i < n; i++)
        {
            length[i] = 1;
            previous[i] = -1;
            for (int j = 0; j < i; j++)
                if (points[j].Value + CurveSlack >= points[i].Value && length[j] + 1 > length[i])
                {
                    length[i] = length[j] + 1;
                    previous[i] = j;
                }
            if (length[i] > length[best]) best = i;
        }
        if (length[best] == n) return false;
        var keep = new HashSet<int>();
        for (int i = best; i >= 0; i = previous[i]) keep.Add(points[i].Key);
        foreach (var point in points.Where(p => !keep.Contains(p.Key))) curve.Remove(point.Key);
        return true;
    }

    private Task<double?> KnownOrReadAttenuationAsync(string ip, int volume)
    {
        if (LoudnessCurve(ip).TryGetValue(volume, out double known)) return Task.FromResult<double?>(known);
        return _noAttenuation.Contains(LoudnessKey(ip)) ? Task.FromResult<double?>(null) : ReadAttenuationAsync(ip, volume);
    }

    internal static double? AttenuationAt(IReadOnlyDictionary<int, double> curve, int volume)
    {
        if (curve.TryGetValue(volume, out double exact)) return exact;
        var below = curve.Where(p => p.Key < volume).OrderByDescending(p => p.Key).Select(p => (KeyValuePair<int, double>?)p).FirstOrDefault();
        var above = curve.Where(p => p.Key > volume).OrderBy(p => p.Key).Select(p => (KeyValuePair<int, double>?)p).FirstOrDefault();
        if (below is { } low && above is { } high)
            return low.Value + (high.Value - low.Value) * (volume - low.Key) / (high.Key - low.Key);
        if (below is { } lower) return Math.Max(0, lower.Value - (volume - lower.Key) * LoudnessDbPerStep);
        if (above is { } upper) return upper.Value + (upper.Key - volume) * LoudnessDbPerStep;
        return null;
    }

    internal static double LoudnessBelowDb(int volume, double? attenuation, LoudnessSettings settings, IReadOnlyDictionary<int, double> curve)
    {
        double steps = (settings.Reference - volume) * LoudnessDbPerStep;
        if ((attenuation ?? AttenuationAt(curve, volume)) is not double current) return steps;
        double? reference = AttenuationAt(curve, settings.Reference);
        return reference is double atReference ? current - atReference : steps;
    }

    private double LoudnessBelowDb(string ip, int volume, double? attenuation, LoudnessSettings settings) =>
        LoudnessBelowDb(volume, attenuation, settings, LoudnessCurve(ip));

    internal (double Bass, double Treble, double Deep) LoudnessPreview(string ip, int volume, LoudnessSettings settings, string? input = null)
    {
        var (bass, treble, deep) = LoudnessPreviewGains(ip, volume, settings, input);
        if (settings.CutMids || AttenuationAt(LoudnessCurve(ip), volume) is not double room) return (bass, treble, deep);
        var limited = LimitBoost(bass, treble, deep, room);
        return (limited.Bass, limited.Treble, limited.Deep);
    }

    internal double LoudnessPreviewBelow(string ip, int volume, LoudnessSettings settings)
    {
        if (settings.Fixed) return Math.Clamp(settings.Level, 0, LoudnessMaxLevel);
        var known = LoudnessCurve(ip);
        return known.Count > 0 ? LoudnessBelowDb(volume, AttenuationAt(known, volume), settings, known) : (settings.Reference - volume) * LoudnessDbPerStep;
    }

    private (double Bass, double Treble, double Deep) LoudnessPreviewGains(string ip, int volume, LoudnessSettings settings, string? input)
    {
        if (input != null && InputLevelOf(settings, input) is double level && level != 0)
        {
            var known = LoudnessCurve(ip);
            double below = settings.Fixed ? Math.Clamp(settings.Level, 0, LoudnessMaxLevel)
                : known.Count > 0 ? LoudnessBelowDb(volume, AttenuationAt(known, volume), settings, known) : (settings.Reference - volume) * LoudnessDbPerStep;
            return LoudnessGainsBelow(below - level, settings);
        }
        if (settings.Fixed) return LoudnessGains(volume, settings);
        var curve = LoudnessCurve(ip);
        return curve.Count > 0
            ? LoudnessGainsBelow(LoudnessBelowDb(volume, AttenuationAt(curve, volume), settings, curve), settings)
            : LoudnessGains(volume, settings);
    }

    private string SerializeLoudnessCurves() => string.Join('\u0002', _loudnessCurves.Where(c => c.Value.Count > 0).Select(c =>
        c.Key + '\u0001' + string.Join(';', c.Value.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Key}:{p.Value:0.##}")))));

    private void ParseLoudnessCurves(string value)
    {
        _loudnessCurves.Clear();
        foreach (string entry in value.Split('\u0002', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = entry.Split('\u0001');
            if (parts.Length != 2 || parts[0].Length == 0) continue;
            var curve = new SortedDictionary<int, double>();
            foreach (string point in parts[1].Split(';', StringSplitOptions.RemoveEmptyEntries))
                if (point.Split(':') is [var v, var db] && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int volume) &&
                    double.TryParse(db, NumberStyles.Float, CultureInfo.InvariantCulture, out double attenuation) && volume is >= 0 and <= 100)
                    curve[volume] = attenuation;
            CleanLoudnessCurve(curve);
            if (curve.Count > 0) _loudnessCurves[parts[0]] = curve;
        }
    }
}
