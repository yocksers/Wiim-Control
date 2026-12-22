using System.Runtime.CompilerServices;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace WiimControl;

sealed partial class WiimController
{
    private const int ArtColorSamples = 40;
    private const int ArtColorHues = 36;
    private const double ArtColorMinShare = 0.04;

    private static readonly ConditionalWeakTable<Bitmap, StrongBox<Color?>> ArtColors = new();

    internal static Task<Color?> ArtColorAsync(Bitmap bitmap)
    {
        lock (ArtColors)
            if (ArtColors.TryGetValue(bitmap, out var known)) return Task.FromResult(known.Value);
        return Task.Run(() =>
        {
            var color = FindArtColor(bitmap);
            lock (ArtColors) ArtColors.AddOrUpdate(bitmap, new StrongBox<Color?>(color));
            return color;
        });
    }

    internal static Color? FindArtColor(Bitmap bitmap)
    {
        try
        {
            using var pixels = ReadPixels(bitmap);
            if (pixels == null) return null;
            using var small = pixels.Resize(new SKImageInfo(ArtColorSamples, ArtColorSamples, SKColorType.Bgra8888, SKAlphaType.Premul), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            return small == null ? null : DominantColor(small);
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or ArgumentException or NullReferenceException)
        {
            return null;
        }
    }

    private static Color? DominantColor(SKBitmap pixels)
    {
        var weights = new double[ArtColorHues];
        var red = new double[ArtColorHues];
        var green = new double[ArtColorHues];
        var blue = new double[ArtColorHues];
        int counted = 0;
        for (int y = 0; y < pixels.Height; y++)
            for (int x = 0; x < pixels.Width; x++)
            {
                var c = pixels.GetPixel(x, y);
                if (c.Alpha < 128) continue;
                counted++;
                c.ToHsv(out float hue, out float saturation, out float value);
                if (saturation < 22 || value < 18) continue;
                int bucket = (int)(hue / 360f * ArtColorHues) % ArtColorHues;
                double weight = saturation / 100.0 * (value / 100.0);
                weights[bucket] += weight;
                red[bucket] += c.Red * weight;
                green[bucket] += c.Green * weight;
                blue[bucket] += c.Blue * weight;
            }
        if (counted == 0) return null;

        int best = -1;
        double bestWeight = 0;
        for (int i = 0; i < ArtColorHues; i++)
        {
            double around = weights[(i + ArtColorHues - 1) % ArtColorHues] + weights[i] + weights[(i + 1) % ArtColorHues];
            if (around > bestWeight) (best, bestWeight) = (i, around);
        }
        if (best < 0 || bestWeight < counted * ArtColorMinShare) return null;

        double r = 0, g = 0, b = 0;
        foreach (int i in new[] { (best + ArtColorHues - 1) % ArtColorHues, best, (best + 1) % ArtColorHues })
        {
            r += red[i];
            g += green[i];
            b += blue[i];
        }
        var mean = new SKColor((byte)Math.Round(r / bestWeight), (byte)Math.Round(g / bestWeight), (byte)Math.Round(b / bestWeight));
        mean.ToHsv(out float h, out float s, out float v);
        var shown = SKColor.FromHsv(h, Math.Clamp(s, 35, 85), Math.Clamp(v, 55, 90));
        return Color.FromRgb(shown.Red, shown.Green, shown.Blue);
    }
}
