using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double StageFadeWidth = 160;

        private readonly Panel _npStageFade = new();
        private (double Left, double Right, double Width, double Top, double Height, double Fade)? _stageFadeShape;
        private bool _stageFadeHooked;

        private double StageScale() =>
            _npStageBox.Bounds.Width > 0 && _npStageBox.Child is { Bounds.Width: > 0 } child ? _npStageBox.Bounds.Width / child.Bounds.Width : 1;

        private void ApplyStageFade()
        {
            if (!_stageFadeHooked)
            {
                _stageFadeHooked = true;
                _npStageBox.PropertyChanged += (_, e) => { if (e.Property == BoundsProperty) ApplyStageFade(); };
                _npStageFade.PropertyChanged += (_, e) => { if (e.Property == BoundsProperty) ApplyStageFade(); };
            }
            bool open = NpStyle == NowPlayingStyle.Mascot && _npStageBox.IsVisible;
            if (_npStageBox.ClipToBounds == open) _npStageBox.ClipToBounds = !open;
            if (!open)
            {
                if (_stageFadeShape == null) return;
                _stageFadeShape = null;
                _npStageFade.OpacityMask = null;
                _npStageFade.Clip = null;
                return;
            }
            var box = _npStageBox.Bounds;
            double width = _npStageFade.Bounds.Width;
            if (width <= 0 || box.Width <= 0) return;
            double fade = StageFadeWidth * StageScale();
            var shape = (box.Left, box.Right, width, box.Top, box.Height, fade);
            if (_stageFadeShape == shape) return;
            _stageFadeShape = shape;
            _npStageFade.Clip = new RectangleGeometry(new Rect(0, box.Top, width, box.Height));
            double At(double x) => Math.Clamp(x / width, 0, 1);
            _npStageFade.OpacityMask = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Absolute),
                EndPoint = new RelativePoint(width, 0, RelativeUnit.Absolute),
                GradientStops =
                {
                    new GradientStop(Colors.Transparent, At(box.Left - fade)),
                    new GradientStop(Colors.Black, At(box.Left)),
                    new GradientStop(Colors.Black, At(box.Right)),
                    new GradientStop(Colors.Transparent, At(box.Right + fade))
                }
            };
        }
    }
}
