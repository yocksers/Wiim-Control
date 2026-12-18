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

    private async Task<double?> ReadAttenuationAsync(string ip, int volume)
    {
        var headroom = SendToDeviceAsync(ip, "EQGetHeadroom");
        var status = GetDeviceVolumeAsync(ip);
        await Task.WhenAll(headroom, status);
        if (ParseVolumeAttenuation(headroom.Result) is not double attenuation)
        {
            if (headroom.Result != null) _noAttenuation.Add(LoudnessKey(ip));
            return null;
        }
        if (status.Result?.Volume != volume) return null;
        var curve = LoudnessCurve(ip);
        if (!curve.TryGetValue(volume, out double known) || Math.Abs(known - attenuation) > 0.01)
        {
            curve[volume] = attenuation;
            SaveConfig();
        }
        return attenuation;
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
        double steps = Math.Max(0, settings.Reference - volume) * LoudnessDbPerStep;
        if ((attenuation ?? AttenuationAt(curve, volume)) is not double current) return steps;
        double? reference = AttenuationAt(curve, settings.Reference);
        return reference is double atReference ? Math.Max(0, current - atReference) : steps;
    }

    private double LoudnessBelowDb(string ip, int volume, double? attenuation, LoudnessSettings settings) =>
        LoudnessBelowDb(volume, attenuation, settings, LoudnessCurve(ip));

    internal (double Bass, double Treble) LoudnessPreview(string ip, int volume, LoudnessSettings settings)
    {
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
            if (curve.Count > 0) _loudnessCurves[parts[0]] = curve;
        }
    }
}
