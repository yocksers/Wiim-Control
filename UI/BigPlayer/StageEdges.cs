using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double StageFadeWidth = 160;
        private const double StageFadeReach = 12;

        private readonly Panel _npStageFade = new();
        private (double Left, double Right, double Width, double Top, double Height, double Fade)? _stageFadeShape;
        private bool _stageFadeHooked;
        private LinearGradientBrush? _stageFadeBrush;
        private bool _stageFadeNeeded = true;
        private bool _stageFadeBeyond;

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
            bool beyondEdges = open || NpStyle == NowPlayingStyle.Polaroid;
            if (_npStageBox.ClipToBounds == beyondEdges) _npStageBox.ClipToBounds = !beyondEdges;
            if (!open)
            {
                if (_stageFadeShape == null) return;
                _stageFadeShape = null;
                _stageFadeBrush = null;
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
            _stageFadeBrush = new LinearGradientBrush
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
            _stageFadeNeeded = true;
            ShowStageFade();
            UpdateStageFadeNeed();
        }

        private void ShowStageFade()
        {
            var mask = _stageFadeNeeded ? _stageFadeBrush : null;
            if (!ReferenceEquals(_npStageFade.OpacityMask, mask)) _npStageFade.OpacityMask = mask;
            if (_stageFadeShape is not { } shape) return;
            var clip = !_stageFadeNeeded && _stageFadeBeyond
                ? new Rect(shape.Left, shape.Top, Math.Max(0, shape.Right - shape.Left), shape.Height)
                : new Rect(0, shape.Top, shape.Width, shape.Height);
            if (_npStageFade.Clip is not RectangleGeometry current || current.Rect != clip) _npStageFade.Clip = new RectangleGeometry(clip);
        }

        private void UpdateStageFadeNeed()
        {
            if (_stageFadeBrush == null) return;
            double width = _npStage.Bounds.Width;
            if (width <= 0) return;
            bool needed = false, beyond = false;
            foreach (var child in _npStage.Children)
            {
                if (!child.IsVisible || child.Bounds.Width <= 0 || child.TransformToVisual(_npStage) is not { } toStage) continue;
                var area = new Rect(child.Bounds.Size).TransformToAABB(toStage);
                bool left = area.Left < StageFadeReach, right = area.Right > width - StageFadeReach;
                if (!left && !right) continue;
                if ((left && area.Right > -StageFadeWidth) || (right && area.Left < width + StageFadeWidth))
                {
                    needed = true;
                    break;
                }
                beyond = true;
            }
            if (needed == _stageFadeNeeded && beyond == _stageFadeBeyond) return;
            _stageFadeNeeded = needed;
            _stageFadeBeyond = beyond;
            ShowStageFade();
        }
    }
}
