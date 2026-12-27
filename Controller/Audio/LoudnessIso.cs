using System.Numerics;

namespace WiimControl;

sealed partial class WiimController
{
    internal const int LoudnessMinReferenceSpl = 50, LoudnessMaxReferenceSpl = 90;
    private const double IsoMinPhon = 20;

    private static readonly double[] IsoFrequencies =
        [20, 25, 31.5, 40, 50, 63, 80, 100, 125, 160, 200, 250, 315, 400, 500, 630, 800, 1000, 1250, 1600, 2000, 2500, 3150, 4000, 5000, 6300, 8000, 10000, 12500];

    private static readonly double[] IsoExponent =
        [0.532, 0.506, 0.480, 0.455, 0.432, 0.409, 0.387, 0.367, 0.349, 0.330, 0.315, 0.301, 0.288, 0.276, 0.267, 0.259, 0.253, 0.250, 0.246, 0.244, 0.243, 0.243, 0.243, 0.242, 0.242, 0.245, 0.254, 0.271, 0.301];

    private static readonly double[] IsoTransfer =
        [-31.6, -27.2, -23.0, -19.1, -15.9, -13.0, -10.3, -8.1, -6.2, -4.5, -3.1, -2.0, -1.1, -0.4, 0.0, 0.3, 0.5, 0.0, -2.7, -4.1, -1.0, 1.7, 2.5, 1.2, -2.1, -7.1, -11.2, -10.7, -3.1];

    private static readonly double[] IsoThreshold =
        [78.5, 68.7, 59.5, 51.1, 44.0, 37.5, 31.5, 26.5, 22.1, 17.9, 14.4, 11.4, 8.6, 6.2, 4.4, 3.0, 2.2, 2.4, 3.5, 1.7, -1.3, -4.2, -6.0, -5.4, -1.5, 6.0, 12.6, 13.9, 12.3];

    private static double IsoLevelAt(int index, double phon)
    {
        double af = IsoExponent[index], lu = IsoTransfer[index], tf = IsoThreshold[index];
        double a = 4.47e-3 * (Math.Pow(10, 0.025 * phon) - 1.15) + Math.Pow(0.4 * Math.Pow(10, (tf + lu) / 10 - 9), af);
        return 10 / af * Math.Log10(a) - lu + 94;
    }

    internal static double IsoLevel(double frequency, double phon)
    {
        frequency = Math.Clamp(frequency, IsoFrequencies[0], IsoFrequencies[^1]);
        int upper = Array.FindIndex(IsoFrequencies, f => f >= frequency);
        if (upper <= 0 || IsoFrequencies[upper] == frequency) return IsoLevelAt(Math.Max(0, upper), phon);
        int lower = upper - 1;
        double t = Math.Log(frequency / IsoFrequencies[lower]) / Math.Log(IsoFrequencies[upper] / IsoFrequencies[lower]);
        return IsoLevelAt(lower, phon) + (IsoLevelAt(upper, phon) - IsoLevelAt(lower, phon)) * t;
    }

    internal static double IsoBoost(double frequency, double referencePhon, double below)
    {
        double reference = Math.Clamp(referencePhon, IsoMinPhon, LoudnessMaxReferenceSpl);
        double listening = Math.Max(IsoMinPhon, reference - Math.Max(0, below));
        if (listening >= reference) return 0;
        return Math.Max(0, IsoLevel(frequency, listening) - listening - (IsoLevel(frequency, reference) - reference));
    }

    private const double ShelfSampleRate = 48000;
    private const int IsoFitSweeps = 300;

    private static double[] IsoFitFrequencies(LoudnessSettings settings) =>
        [.. IsoFrequencies.Where(f => f >= Math.Max(LoudnessMinSpeakerLow, settings.SpeakerLow) - 0.5 &&
                                      !(settings.KeepClear && f > LoudnessClearFrom && f < LoudnessClearTo))];

    internal static double ShelfDb(PeqFilter filter, double frequency, double q, double gain, double at)
    {
        double a = Math.Pow(10, gain / 40), w0 = 2 * Math.PI * frequency / ShelfSampleRate, alpha = Math.Sin(w0) / (2 * q), cos = Math.Cos(w0);
        double s = 2 * Math.Sqrt(a) * alpha;
        double[] b, d;
        if (filter == PeqFilter.LowShelf)
        {
            b = [a * (a + 1 - (a - 1) * cos + s), 2 * a * (a - 1 - (a + 1) * cos), a * (a + 1 - (a - 1) * cos - s)];
            d = [a + 1 + (a - 1) * cos + s, -2 * (a - 1 + (a + 1) * cos), a + 1 + (a - 1) * cos - s];
        }
        else
        {
            b = [a * (a + 1 + (a - 1) * cos + s), -2 * a * (a - 1 + (a + 1) * cos), a * (a + 1 + (a - 1) * cos - s)];
            d = [a + 1 - (a - 1) * cos + s, 2 * (a - 1 - (a + 1) * cos), a + 1 - (a - 1) * cos - s];
        }
        var z = Complex.Exp(new Complex(0, -2 * Math.PI * at / ShelfSampleRate));
        var response = (b[0] + b[1] * z + b[2] * z * z) / (d[0] + d[1] * z + d[2] * z * z);
        return 20 * Math.Log10(response.Magnitude);
    }

    private static double[] ShelfShape(double[] frequencies, PeqFilter filter, double frequency, double q) =>
        [.. frequencies.Select(f => ShelfDb(filter, frequency, q, 1, f))];

    internal static IReadOnlyList<(double Frequency, double Db)> IsoTarget(double below, LoudnessSettings settings)
    {
        double effective = LoudnessEffectiveBelow(below, settings);
        int reference = LoudnessReferenceSplOf(settings);
        return [.. IsoFrequencies.Select(f => (f, IsoBoost(f, reference, effective)))];
    }

    internal static (double Bass, double Treble, double Deep) IsoShelfGains(double below, LoudnessSettings settings, double scale)
    {
        if (below <= 0 || scale <= 0) return (0, 0, 0);
        var frequencies = IsoFitFrequencies(settings);
        int reference = LoudnessReferenceSplOf(settings);
        double[] target = [.. frequencies.Select(f => IsoBoost(f, reference, below) * scale)];
        if (target.All(t => t <= 0)) return (0, 0, 0);
        var shapes = new List<double[]>
        {
            ShelfShape(frequencies, PeqFilter.LowShelf, BassFrequencyOf(settings), BassQOf(settings)),
            ShelfShape(frequencies, PeqFilter.HighShelf, settings.TrebleFrequency, LoudnessTrebleQ)
        };
        var limits = new List<double> { LoudnessMaxBass, LoudnessMaxTreble };
        if (settings.DeepBass)
        {
            shapes.Add(ShelfShape(frequencies, PeqFilter.LowShelf, DeepFrequencyOf(settings), LoudnessDeepQ));
            limits.Add(LoudnessMaxDeep);
        }
        var gains = BoundedLeastSquares(shapes, target, limits);
        return (gains[0], gains[1], settings.DeepBass ? gains[2] : 0);
    }

    private static double[] BoundedLeastSquares(IReadOnlyList<double[]> shapes, double[] target, IReadOnlyList<double> limits)
    {
        var gains = new double[shapes.Count];
        var residual = target.ToArray();
        for (int sweep = 0; sweep < IsoFitSweeps; sweep++)
        {
            double largest = 0;
            for (int j = 0; j < shapes.Count; j++)
            {
                var shape = shapes[j];
                double energy = 0, overlap = 0;
                for (int i = 0; i < shape.Length; i++)
                {
                    energy += shape[i] * shape[i];
                    overlap += shape[i] * (residual[i] + gains[j] * shape[i]);
                }
                if (energy <= 0) continue;
                double next = Math.Clamp(overlap / energy, 0, limits[j]);
                double delta = next - gains[j];
                if (delta == 0) continue;
                for (int i = 0; i < shape.Length; i++) residual[i] -= delta * shape[i];
                gains[j] = next;
                largest = Math.Max(largest, Math.Abs(delta));
            }
            if (largest < 1e-4) break;
        }
        return gains;
    }

    private static readonly int[] DeepBandChoices = [8, 7, 6, 5, 4, 3, 2, 1, 9, 10];

    internal static LoudnessSettings WithFreeDeepBand(LoudnessSettings settings)
    {
        int Free(int wanted, int bass, int treble, int count) =>
            wanted != bass && wanted != treble && wanted >= 1 && wanted <= count ? wanted : DeepBandChoices.First(b => b <= count && b != bass && b != treble);
        return settings with
        {
            DeepBand = Free(settings.DeepBand, settings.BassBand, settings.TrebleBand, PeqBandCount),
            RoomFitDeep = Free(settings.RoomFitDeep, settings.RoomFitBass, settings.RoomFitTreble, RoomFitUsableBands)
        };
    }
}
