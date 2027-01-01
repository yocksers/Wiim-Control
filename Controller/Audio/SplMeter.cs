using System.Globalization;
using System.Text.RegularExpressions;

namespace WiimControl;

sealed record MicCalibration(double Sensitivity, double? AnalogGain, string Serial, IReadOnlyList<(double Frequency, double Db)> Points, bool Literal = false,
    bool AtUnityGain = false)
{
    private const double MiniDspNominal = -30;
    private const double SineBelowFullScale = 3.01;
    private static readonly Regex DaytonPattern = new(@"^\s*\*\s*1000\s*Hz\s+([-+]?\d+(?:\.\d+)?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline);
    private static readonly Regex LiteralPattern = new(@"^\W*Sensitivity\s+([-+]?\d+(?:\.\d+)?)\s*dBFS", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline);

    internal double ReferenceDbfs => AtUnityGain ? Sensitivity - SineBelowFullScale : Literal || AnalogGain != null ? Sensitivity : MiniDspNominal + Sensitivity;

    private static readonly Regex SensitivityPattern = new(@"Sens\s*Factor\s*=\s*([-+]?\d+(?:\.\d+)?)\s*dB", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex GainPattern = new(@"AGain\s*=\s*([-+]?\d+(?:\.\d+)?)\s*dB", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex SerialPattern = new(@"SERNO\s*:\s*([A-Za-z0-9\-]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static MicCalibration? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var sensitivity = SensitivityPattern.Match(text);
        bool literal = !sensitivity.Success;
        if (literal) sensitivity = LiteralPattern.Match(text);
        bool atUnityGain = !sensitivity.Success;
        if (atUnityGain)
        {
            literal = false;
            sensitivity = DaytonPattern.Match(text);
        }
        if (!sensitivity.Success || !double.TryParse(sensitivity.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double sens)) return null;
        double? gain = GainPattern.Match(text) is { Success: true } g && double.TryParse(g.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double a)
            ? a : null;
        string serial = SerialPattern.Match(text) is { Success: true } s ? s.Groups[1].Value : string.Empty;
        var points = new List<(double, double)>();
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || !(char.IsDigit(line[0]) || line[0] == '.')) continue;
            var parts = line.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 ||
                !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double frequency) ||
                !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double db) ||
                frequency <= 0 || double.IsNaN(db) || Math.Abs(db) > 60) continue;
            if (points.Count > 0 && frequency <= points[^1].Item1) continue;
            points.Add((frequency, db));
        }
        return points.Count >= 2 ? new MicCalibration(sens, gain, serial, points, literal, atUnityGain) : null;
    }

    internal string Serialize() => string.Join('|',
        Sensitivity.ToString("R", CultureInfo.InvariantCulture),
        AnalogGain?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty,
        Serial,
        string.Join(';', Points.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Frequency:R}:{p.Db:R}"))),
        AtUnityGain ? "2" : Literal ? "1" : "0");

    internal static MicCalibration? Deserialize(string? text)
    {
        var parts = (text ?? string.Empty).Split('|');
        if (parts.Length is not (4 or 5) || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double sens)) return null;
        double? gain = double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double g) ? g : null;
        var points = new List<(double, double)>();
        foreach (string pair in parts[3].Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var fd = pair.Split(':');
            if (fd.Length == 2 && double.TryParse(fd[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double f) &&
                double.TryParse(fd[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) points.Add((f, d));
        }
        return points.Count >= 2 ? new MicCalibration(sens, gain, parts[2], points, parts.Length == 5 && parts[4] == "1", parts.Length == 5 && parts[4] == "2") : null;
    }

    internal double ResponseAt(double frequency)
    {
        if (frequency <= Points[0].Frequency) return Points[0].Db;
        if (frequency >= Points[^1].Frequency) return Points[^1].Db;
        int upper = 1;
        while (Points[upper].Frequency < frequency) upper++;
        var (f0, d0) = Points[upper - 1];
        var (f1, d1) = Points[upper];
        double t = Math.Log(frequency / f0) / Math.Log(f1 / f0);
        return d0 + (d1 - d0) * t;
    }
}

sealed class SplMeter
{
    internal const double CalibratorSpl = 94;
    internal const int BlockSize = 8192;
    private const double SlowSeconds = 1.0;
    private const double ClipLevel = 0.98;

    private readonly MicCalibration _calibration;
    private readonly int _sampleRate;
    private readonly double[] _window = new double[BlockSize];
    private readonly double[] _weights = new double[BlockSize / 2 + 1];
    private readonly double _windowPower;
    private double _meanSquare = double.NaN;

    internal SplMeter(MicCalibration calibration, int sampleRate)
    {
        _calibration = calibration;
        _sampleRate = sampleRate;
        double power = 0;
        for (int i = 0; i < BlockSize; i++)
        {
            _window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / BlockSize);
            power += _window[i] * _window[i];
        }
        _windowPower = power;
        for (int k = 1; k < _weights.Length; k++)
        {
            double frequency = (double)k * sampleRate / BlockSize;
            double db = frequency < 10 ? double.NegativeInfinity : CWeighting(frequency) - calibration.ResponseAt(frequency);
            _weights[k] = double.IsNegativeInfinity(db) ? 0 : Math.Pow(10, db / 10);
        }
    }

    internal bool Clipping { get; private set; }

    internal double? Spl(double volumeOffset) =>
        double.IsNaN(_meanSquare) || _meanSquare <= 0 ? null : SplOf(10 * Math.Log10(_meanSquare), _calibration.ReferenceDbfs, volumeOffset);

    internal static double SplOf(double dbfs, double referenceDbfs, double volumeOffset) => CalibratorSpl + dbfs - referenceDbfs + volumeOffset;

    internal static double InputDbfs(float[] samples)
    {
        double sum = 0;
        foreach (float sample in samples) sum += sample * (double)sample;
        return sum > 0 ? 10 * Math.Log10(sum / samples.Length) + 3.01 : double.NegativeInfinity;
    }

    internal static double CWeighting(double frequency)
    {
        double f2 = frequency * frequency;
        double response = 12194.0 * 12194.0 * f2 / ((f2 + 20.6 * 20.6) * (f2 + 12194.0 * 12194.0));
        return 20 * Math.Log10(response) + 0.0619;
    }

    internal double WeightedMeanSquare(float[] samples)
    {
        var re = new double[BlockSize];
        var im = new double[BlockSize];
        int offset = samples.Length - BlockSize;
        for (int i = 0; i < BlockSize; i++) re[i] = samples[offset + i] * _window[i];
        Fft(re, im);
        double sum = 0;
        for (int k = 1; k < BlockSize / 2; k++) sum += 2 * (re[k] * re[k] + im[k] * im[k]) * _weights[k];
        return sum / (BlockSize * _windowPower);
    }

    internal void Feed(float[] samples, double seconds)
    {
        if (samples.Length < BlockSize) return;
        double peak = 0;
        for (int i = samples.Length - BlockSize; i < samples.Length; i++) peak = Math.Max(peak, Math.Abs(samples[i]));
        Clipping = peak >= ClipLevel;
        double block = WeightedMeanSquare(samples);
        if (double.IsNaN(_meanSquare)) _meanSquare = block;
        else _meanSquare += (block - _meanSquare) * (1 - Math.Exp(-seconds / SlowSeconds));
    }

    internal static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }
        for (int length = 2; length <= n; length <<= 1)
        {
            double angle = -2 * Math.PI / length;
            double wr = Math.Cos(angle), wi = Math.Sin(angle);
            for (int start = 0; start < n; start += length)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < length / 2; k++)
                {
                    int a = start + k, b = a + length / 2;
                    double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                    double next = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr;
                    cr = next;
                }
            }
        }
    }
}

sealed class PinkNoise(int seed = 1)
{
    internal const double LevelDbfs = -20;
    internal const double TargetSpl = 70;
    internal static readonly double TargetRms = Math.Pow(10, LevelDbfs / 20) / Math.Sqrt(2);
    private static readonly Lazy<double> RawRms = new(() =>
    {
        var probe = new PinkNoise(12345);
        const int count = 1 << 19;
        double sum = 0;
        for (int i = 0; i < count; i++)
        {
            double value = probe.Raw();
            if (i >= 4096) sum += value * value;
        }
        return Math.Sqrt(sum / (count - 4096));
    });
    private readonly Random _random = new(seed);
    private double _b0, _b1, _b2, _b3, _b4, _b5, _b6;
    private double _highPass, _lastIn;

    internal double Next() => Math.Clamp(Raw() * TargetRms / RawRms.Value, -1, 1);

    private double Raw()
    {
        double white = Gaussian();
        _b0 = 0.99886 * _b0 + white * 0.0555179;
        _b1 = 0.99332 * _b1 + white * 0.0750759;
        _b2 = 0.96900 * _b2 + white * 0.1538520;
        _b3 = 0.86650 * _b3 + white * 0.3104856;
        _b4 = 0.55000 * _b4 + white * 0.5329522;
        _b5 = -0.7616 * _b5 - white * 0.0168980;
        double pink = _b0 + _b1 + _b2 + _b3 + _b4 + _b5 + _b6 + white * 0.5362;
        _b6 = white * 0.115926;
        _highPass = 0.9974 * (_highPass + pink - _lastIn);
        _lastIn = pink;
        return _highPass;
    }

    private double Gaussian()
    {
        double u1 = 1 - _random.NextDouble(), u2 = _random.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    internal byte[] Pcm24Stereo(int frames)
    {
        var pcm = new byte[frames * 6];
        for (int f = 0; f < frames; f++)
        {
            int value = (int)Math.Round(Next() * 8388607);
            for (int c = 0; c < 2; c++)
            {
                int at = f * 6 + c * 3;
                pcm[at] = (byte)value;
                pcm[at + 1] = (byte)(value >> 8);
                pcm[at + 2] = (byte)(value >> 16);
            }
        }
        return pcm;
    }
}
