using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double CoverShadowPad = 72;
        private static readonly BoxShadows CoverShadowLook = BoxShadows.Parse("0 12 48 0 #E0000000");
        private static readonly Dictionary<(int Width, int Height), Bitmap> CoverShadows = new();
        private readonly Image _npCoverShadow = new() { Stretch = Stretch.Fill, IsHitTestVisible = false, Margin = new Thickness(-CoverShadowPad) };

        private void HookCoverShadow()
        {
            _npCoverCard.PropertyChanged += (_, e) =>
            {
                if (e.Property == WidthProperty || e.Property == HeightProperty) UpdateCoverShadow();
            };
            UpdateCoverShadow();
        }

        private void UpdateCoverShadow()
        {
            double width = _npCoverCard.Width, height = _npCoverCard.Height;
            if (double.IsNaN(width) || double.IsNaN(height) || width <= 0 || height <= 0) return;
            _npCoverShadow.Source = CoverShadow((int)Math.Round(width), (int)Math.Round(height));
        }

        private static Bitmap CoverShadow(int width, int height)
        {
            if (CoverShadows.TryGetValue((width, height), out var cached)) return cached;
            var size = new Size(width + CoverShadowPad * 2, height + CoverShadowPad * 2);
            var host = new Border
            {
                Width = size.Width, Height = size.Height,
                Child = new Border
                {
                    Width = width, Height = height, Margin = new Thickness(CoverShadowPad), CornerRadius = new CornerRadius(CoverCorner),
                    BoxShadow = CoverShadowLook
                }
            };
            host.Measure(size);
            host.Arrange(new Rect(size));
            var bitmap = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96));
            bitmap.Render(host);
            CoverShadows[(width, height)] = bitmap;
            return bitmap;
        }
    }
}
