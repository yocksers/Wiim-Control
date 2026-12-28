using System.Numerics;

namespace WiimControl;

sealed partial class PeqGraph
{
    public const double MinFrequency = 10, MaxFrequency = 22000, MinGain = -12, MaxGain = 12, MinQ = 0.01, MaxQ = 24;
    private const double SampleRate = 48000;

    public static bool IsPassFilter(PeqFilter filter) => filter is PeqFilter.LowPass or PeqFilter.HighPass;

    public static double ResponseDb(PeqBand band, double frequency)
    {
        if (band.Filter == PeqFilter.Off || band.Gain == 0 && !IsPassFilter(band.Filter)) return 0;
        double a = Math.Pow(10, band.Gain / 40);
        double w0 = 2 * Math.PI * Math.Min(band.Frequency, SampleRate * 0.49) / SampleRate;
        double cos = Math.Cos(w0), alpha = Math.Sin(w0) / (2 * Math.Max(band.Q, MinQ));
        double b0, b1, b2, a0, a1, a2;
        switch (band.Filter)
        {
            case PeqFilter.LowShelf:
            {
                double s = 2 * Math.Sqrt(a) * alpha;
                b0 = a * ((a + 1) - (a - 1) * cos + s);
                b1 = 2 * a * ((a - 1) - (a + 1) * cos);
                b2 = a * ((a + 1) - (a - 1) * cos - s);
                a0 = (a + 1) + (a - 1) * cos + s;
                a1 = -2 * ((a - 1) + (a + 1) * cos);
                a2 = (a + 1) + (a - 1) * cos - s;
                break;
            }
            case PeqFilter.HighShelf:
            {
                double s = 2 * Math.Sqrt(a) * alpha;
                b0 = a * ((a + 1) + (a - 1) * cos + s);
                b1 = -2 * a * ((a - 1) + (a + 1) * cos);
                b2 = a * ((a + 1) + (a - 1) * cos - s);
                a0 = (a + 1) - (a - 1) * cos + s;
                a1 = 2 * ((a - 1) - (a + 1) * cos);
                a2 = (a + 1) - (a - 1) * cos - s;
                break;
            }
            case PeqFilter.LowPass:
                b0 = (1 - cos) / 2;
                b1 = 1 - cos;
                b2 = (1 - cos) / 2;
                a0 = 1 + alpha;
                a1 = -2 * cos;
                a2 = 1 - alpha;
                break;
            case PeqFilter.HighPass:
                b0 = (1 + cos) / 2;
                b1 = -(1 + cos);
                b2 = (1 + cos) / 2;
                a0 = 1 + alpha;
                a1 = -2 * cos;
                a2 = 1 - alpha;
                break;
            default:
                b0 = 1 + alpha * a;
                b1 = -2 * cos;
                b2 = 1 - alpha * a;
                a0 = 1 + alpha / a;
                a1 = -2 * cos;
                a2 = 1 - alpha / a;
                break;
        }
        double w = 2 * Math.PI * Math.Min(frequency, SampleRate / 2) / SampleRate;
        var z1 = Complex.FromPolarCoordinates(1, -w);
        var z2 = z1 * z1;
        var h = (b0 + b1 * z1 + b2 * z2) / (a0 + a1 * z1 + a2 * z2);
        return 20 * Math.Log10(Math.Max(h.Magnitude, 1e-9));
    }
}
