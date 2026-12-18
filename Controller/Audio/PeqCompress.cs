namespace WiimControl;

sealed record PeqFit(PeqBand[] Bands, double MaxError, double MaxErrorAt, double AverageError);

static class PeqCompress
{
    private const int Points = 240;
    private const double LowEdge = 20, HighEdge = 20000;
    private const double MinFitQ = 0.1, MaxFitQ = 10;
    private const int MergeIterations = 40;
    private const int FinalIterations = 250;
    private const double Step = 1e-4;
    private static readonly double[] Frequencies =
        [.. Enumerable.Range(0, Points).Select(i => LowEdge * Math.Pow(HighEdge / LowEdge, i / (Points - 1.0)))];

    public static bool IsActive(PeqBand band) => band.Filter != PeqFilter.Off && (band.Gain != 0 || PeqGraph.IsPassFilter(band.Filter));

    public static double[] Curve(IEnumerable<PeqBand> bands)
    {
        var curve = new double[Points];
        foreach (var band in bands.Where(IsActive))
            for (int i = 0; i < Points; i++) curve[i] += PeqGraph.ResponseDb(band, Frequencies[i]);
        return curve;
    }

    public static PeqFit? Fit(IReadOnlyList<PeqBand> source, int most)
    {
        var active = source.Where(IsActive).ToList();
        var goal = Curve(active);
        var current = active.ToList();
        while (current.Count > most)
        {
            List<PeqBand>? best = null;
            double bestError = double.MaxValue;
            for (int i = 0; i < current.Count; i++)
                for (int j = i + 1; j < current.Count; j++)
                {
                    if (current[i].Filter != PeqFilter.Peak || current[j].Filter != PeqFilter.Peak) continue;
                    var candidate = current.Where((_, k) => k != i && k != j).ToList();
                    candidate.Add(Merge(current[i], current[j]));
                    candidate = Refine(candidate, goal, [candidate.Count - 1], MergeIterations);
                    double error = Error(candidate, goal);
                    if (error >= bestError) continue;
                    bestError = error;
                    best = candidate;
                }
            if (best == null) return null;
            current = best;
        }
        current = Refine(current, goal, [.. Enumerable.Range(0, current.Count)], FinalIterations);
        var fitted = Curve(current);
        int worst = 0;
        double sum = 0;
        for (int i = 0; i < Points; i++)
        {
            double difference = Math.Abs(fitted[i] - goal[i]);
            sum += difference;
            if (difference > Math.Abs(fitted[worst] - goal[worst])) worst = i;
        }
        return new PeqFit([.. current.OrderBy(b => b.Frequency)], Math.Abs(fitted[worst] - goal[worst]), Frequencies[worst], sum / Points);
    }

    private static PeqBand Merge(PeqBand a, PeqBand b)
    {
        double weightA = Math.Abs(a.Gain) + 0.01, weightB = Math.Abs(b.Gain) + 0.01;
        double frequency = Math.Exp((weightA * Math.Log(a.Frequency) + weightB * Math.Log(b.Frequency)) / (weightA + weightB));
        double gain = Math.Sign(a.Gain) == Math.Sign(b.Gain) ? a.Gain + b.Gain : Math.Abs(a.Gain) >= Math.Abs(b.Gain) ? a.Gain : b.Gain;
        return Clamp(new PeqBand(PeqFilter.Peak, frequency, Math.Min(a.Q, b.Q) * 0.8, gain));
    }

    private static PeqBand Clamp(PeqBand band) => band with
    {
        Frequency = Math.Clamp(band.Frequency, LowEdge, HighEdge),
        Gain = Math.Clamp(band.Gain, PeqGraph.MinGain, PeqGraph.MaxGain),
        Q = Math.Clamp(band.Q, MinFitQ, MaxFitQ)
    };

    private static double Error(List<PeqBand> bands, double[] goal)
    {
        var curve = Curve(bands);
        double sum = 0;
        for (int i = 0; i < Points; i++) sum += (curve[i] - goal[i]) * (curve[i] - goal[i]);
        return sum;
    }

    private static double[] Parameters(PeqBand band) => [Math.Log(band.Frequency), band.Gain, Math.Log(band.Q)];

    private static PeqBand FromParameters(PeqBand template, double[] p, int offset) =>
        Clamp(template with { Frequency = Math.Exp(p[offset]), Gain = p[offset + 1], Q = Math.Exp(p[offset + 2]) });

    private static List<PeqBand> Refine(List<PeqBand> bands, double[] goal, int[] free, int iterations)
    {
        var tunable = free.Where(i => bands[i].Filter == PeqFilter.Peak).ToArray();
        if (tunable.Length == 0) return bands;
        int n = tunable.Length * 3;
        var p = tunable.SelectMany(i => Parameters(bands[i])).ToArray();
        var fixedCurve = Curve(bands.Where((_, i) => !tunable.Contains(i)));
        List<PeqBand> Build(double[] values)
        {
            var result = bands.ToList();
            for (int t = 0; t < tunable.Length; t++) result[tunable[t]] = FromParameters(bands[tunable[t]], values, t * 3);
            return result;
        }
        double[] Residuals(double[] values)
        {
            var r = (double[])fixedCurve.Clone();
            for (int t = 0; t < tunable.Length; t++)
            {
                var band = FromParameters(bands[tunable[t]], values, t * 3);
                for (int i = 0; i < Points; i++) r[i] += PeqGraph.ResponseDb(band, Frequencies[i]);
            }
            for (int i = 0; i < Points; i++) r[i] -= goal[i];
            return r;
        }
        static double Sum(double[] r) => r.Sum(v => v * v);
        var residual = Residuals(p);
        double error = Sum(residual), lambda = 1e-2;
        for (int iteration = 0; iteration < iterations; iteration++)
        {
            var jacobian = new double[Points, n];
            for (int k = 0; k < n; k++)
            {
                var moved = (double[])p.Clone();
                moved[k] += Step;
                var shifted = Residuals(moved);
                for (int i = 0; i < Points; i++) jacobian[i, k] = (shifted[i] - residual[i]) / Step;
            }
            var normal = new double[n, n];
            var gradient = new double[n];
            for (int a = 0; a < n; a++)
            {
                for (int i = 0; i < Points; i++) gradient[a] += jacobian[i, a] * residual[i];
                for (int b = a; b < n; b++)
                {
                    double s = 0;
                    for (int i = 0; i < Points; i++) s += jacobian[i, a] * jacobian[i, b];
                    normal[a, b] = normal[b, a] = s;
                }
            }
            bool improved = false;
            for (int attempt = 0; attempt < 8 && !improved; attempt++)
            {
                var system = (double[,])normal.Clone();
                for (int a = 0; a < n; a++) system[a, a] += lambda * (normal[a, a] + 1e-9);
                if (Solve(system, gradient.Select(g => -g).ToArray()) is not { } delta) break;
                var trial = p.Zip(delta, (x, d) => x + d).ToArray();
                var clamped = Build(trial);
                for (int t = 0; t < tunable.Length; t++)
                {
                    var values = Parameters(clamped[tunable[t]]);
                    trial[t * 3] = values[0];
                    trial[t * 3 + 1] = values[1];
                    trial[t * 3 + 2] = values[2];
                }
                var trialResidual = Residuals(trial);
                double trialError = Sum(trialResidual);
                if (trialError < error)
                {
                    p = trial;
                    residual = trialResidual;
                    improved = error - trialError > 1e-9;
                    error = trialError;
                    lambda = Math.Max(lambda / 3, 1e-7);
                    if (!improved) break;
                }
                else lambda *= 4;
            }
            if (!improved) break;
        }
        return Build(p);
    }

    private static double[]? Solve(double[,] matrix, double[] vector)
    {
        int n = vector.Length;
        var a = (double[,])matrix.Clone();
        var b = (double[])vector.Clone();
        for (int col = 0; col < n; col++)
        {
            int pivot = col;
            for (int row = col + 1; row < n; row++)
                if (Math.Abs(a[row, col]) > Math.Abs(a[pivot, col])) pivot = row;
            if (Math.Abs(a[pivot, col]) < 1e-12) return null;
            if (pivot != col)
            {
                for (int k = 0; k < n; k++) (a[col, k], a[pivot, k]) = (a[pivot, k], a[col, k]);
                (b[col], b[pivot]) = (b[pivot], b[col]);
            }
            for (int row = col + 1; row < n; row++)
            {
                double factor = a[row, col] / a[col, col];
                if (factor == 0) continue;
                for (int k = col; k < n; k++) a[row, k] -= factor * a[col, k];
                b[row] -= factor * b[col];
            }
        }
        var x = new double[n];
        for (int row = n - 1; row >= 0; row--)
        {
            double sum = b[row];
            for (int k = row + 1; k < n; k++) sum -= a[row, k] * x[k];
            x[row] = sum / a[row, row];
        }
        return x;
    }
}
