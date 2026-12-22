using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace WiimControl;

static class PresetPicture
{
    private const double SquareTolerance = 0.12;
    private const double LogoMargin = 8;
    private const int SampleWidth = 32;

    public static void Show(Image art, Control placeholder, Bitmap bitmap)
    {
        art.Source = bitmap;
        art.IsVisible = true;
        placeholder.IsVisible = false;
        double ratio = bitmap.PixelSize.Width / (double)Math.Max(1, bitmap.PixelSize.Height);
        bool square = Math.Abs(ratio - 1) <= SquareTolerance;
        art.Stretch = square ? Stretch.UniformToFill : Stretch.Uniform;
        art.Margin = square ? default : new Thickness(LogoMargin);
        if (!square && art.Parent is Panel holder && EdgeBrush(bitmap, wide: ratio > 1) is { } edge) holder.Background = edge;
    }

    internal static IBrush? EdgeBrush(Bitmap bitmap, bool wide)
    {
        try
        {
            int width = SampleWidth;
            int height = Math.Clamp((int)Math.Round(SampleWidth * bitmap.PixelSize.Height / (double)Math.Max(1, bitmap.PixelSize.Width)), 2, SampleWidth * 4);
            using var sample = bitmap.CreateScaledBitmap(new PixelSize(width, height), BitmapInterpolationMode.MediumQuality);
            var pixels = new byte[width * height * 4];
            var handle = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                sample.CopyPixels(new PixelRect(0, 0, width, height), handle.AddrOfPinnedObject(), pixels.Length, width * 4);
            }
            finally
            {
                handle.Free();
            }
            bool rgba = sample.Format == PixelFormat.Rgba8888;
            Color? Average(IEnumerable<(int X, int Y)> points)
            {
                long r = 0, g = 0, b = 0, count = 0, total = 0;
                foreach (var (x, y) in points)
                {
                    total++;
                    int i = (y * width + x) * 4;
                    if (pixels[i + 3] < 200) continue;
                    r += rgba ? pixels[i] : pixels[i + 2];
                    g += pixels[i + 1];
                    b += rgba ? pixels[i + 2] : pixels[i];
                    count++;
                }
                return count * 2 < total ? null : Color.FromRgb((byte)(r / count), (byte)(g / count), (byte)(b / count));
            }
            var first = wide ? Average(Enumerable.Range(0, width).Select(x => (x, 0))) : Average(Enumerable.Range(0, height).Select(y => (0, y)));
            var last = wide ? Average(Enumerable.Range(0, width).Select(x => (x, height - 1))) : Average(Enumerable.Range(0, height).Select(y => (width - 1, y)));
            if (first is not { } start || last is not { } end) return null;
            return new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = wide ? new RelativePoint(0, 1, RelativeUnit.Relative) : new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = { new GradientStop(start, 0.3), new GradientStop(end, 0.7) }
            };
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }
}
