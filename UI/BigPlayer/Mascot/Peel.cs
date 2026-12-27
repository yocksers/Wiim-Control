using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double PeelGrabReach = 226;
        private const double PeelCorner = MascotCoverLeft + StageCover;
        private const double PeelWalkSeconds = 0.9;
        private const double PeelScratchAt = PeelWalkSeconds;
        private const double PeelScratchSeconds = 1.0;
        private const double PeelPullAt = PeelScratchAt + PeelScratchSeconds;
        private const double PeelPullSeconds = 2.0;
        private const double PeelStuckAt = PeelPullAt + PeelPullSeconds;
        private const double PeelYankAt = PeelStuckAt + 0.6;
        private const double PeelYankSeconds = 0.4;
        private const double PeelSitAt = PeelYankAt + PeelYankSeconds;
        private const double PeelUpAt = PeelSitAt + 1.0;
        private const double PeelCheerAt = PeelUpAt + 0.5;
        private const double PeelSeconds = PeelCheerAt + 1.2;
        private const double PeelStart = 34;
        private const double PeelPulled = 330;
        private const double PeelGone = StageCover * 2 + 40;
        private const double PeelLanded = PeelCorner - PeelPulled - PeelGrabReach - 150;

        private readonly Polygon _peelFlap = new()
        {
            IsVisible = false, IsHitTestVisible = false, Stroke = new SolidColorBrush(Color.Parse("#C9CDD3")), StrokeThickness = 1,
            Fill = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(1, 1, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#FBFAF6"), 0), new GradientStop(Color.Parse("#E4E1D8"), 0.7), new GradientStop(Color.Parse("#CFCBC0"), 1) }
            }
        };
        private readonly Polygon _peelShade = new() { IsVisible = false, IsHitTestVisible = false, Fill = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)) };

        private Control[] PeelProps() => [_peelShade, _peelFlap];

        private static double PeelDepth(double s)
        {
            if (s < PeelPullAt) return PeelStart * Ease(Phase(s, PeelScratchAt + 0.3, PeelScratchSeconds - 0.3)) + (s > PeelScratchAt ? Math.Max(0, Math.Sin(s * 26)) * 3 : 0);
            if (s < PeelStuckAt) return PeelStart + (PeelPulled - PeelStart) * Ease(Phase(s, PeelPullAt, PeelPullSeconds));
            if (s < PeelYankAt) return PeelPulled + Math.Sin((s - PeelStuckAt) * 30) * 4;
            return PeelPulled + (PeelGone - PeelPulled) * Math.Pow(Phase(s, PeelYankAt, PeelYankSeconds), 2);
        }

        private static (List<Point> Kept, List<Point> Flap) PeelShapes(double depth)
        {
            const double size = StageCover;
            double k = 2 * size - depth;
            List<Point> kept, peeled;
            if (k >= size)
            {
                kept = [new(0, 0), new(size, 0), new(size, k - size), new(k - size, size), new(0, size)];
                peeled = [new(size, k - size), new(size, size), new(k - size, size)];
            }
            else if (k > 0)
            {
                kept = [new(0, 0), new(k, 0), new(0, k)];
                peeled = [new(k, 0), new(size, 0), new(size, size), new(0, size), new(0, k)];
            }
            else
            {
                kept = [];
                peeled = [new(0, 0), new(size, 0), new(size, size), new(0, size)];
            }
            return (kept, [.. peeled.Select(p => new Point(k - p.Y, k - p.X))]);
        }

        private void ApplyPeel(double depth)
        {
            var (kept, flap) = PeelShapes(depth);
            if (kept.Count == 0) _npCoverOld.Opacity = 0;
            else _npCoverOld.Clip = new PolylineGeometry(kept, true);
            bool showFlap = depth > 0.5 && depth < PeelGone;
            _peelFlap.IsVisible = _peelShade.IsVisible = showFlap;
            if (!showFlap) return;
            double fade = 1 - Phase(depth, StageCover * 1.6, PeelGone - StageCover * 1.6);
            _peelFlap.Points = [.. flap.Select(p => new Point(p.X + MascotCoverLeft, p.Y))];
            _peelShade.Points = [.. flap.Select(p => new Point(p.X + MascotCoverLeft + 8, p.Y + 10))];
            _peelFlap.Opacity = fade;
            _peelShade.Opacity = fade;
            if (_npBackdropOld.Source != null) BlendBackdrops(1 - Math.Min(1, depth / (StageCover * 2)));
        }

        private double StepMascotPeel(double s)
        {
            double depth = PeelDepth(s);
            ApplyPeel(depth);
            double offset = 0;
            double grabLeft = PeelCorner - Math.Max(PeelStart, Math.Min(depth, PeelPulled)) - PeelGrabReach;
            _mascotFacing.ScaleX = 1;
            if (s < PeelWalkSeconds)
            {
                double from = MascotDanceSpot, to = PeelCorner - PeelGrabReach;
                Canvas.SetLeft(_mascot, from + (to - from) * Ease(s / PeelWalkSeconds));
                WalkPose(s * 1.4, 1);
            }
            else if (s < PeelPullAt)
            {
                Canvas.SetLeft(_mascot, PeelCorner - PeelGrabReach);
                double pick = Math.Sin(s * 26);
                Pose(lean: 18, bounce: 26, arms: (30, -45 + pick * 10), legs: (-14, 14));
                (_mascotGaze.X, _mascotGaze.Y) = (6, 6);
                _mascotEyes.ScaleY = 0.8;
            }
            else if (s < PeelStuckAt)
            {
                Canvas.SetLeft(_mascot, grabLeft);
                double step = Math.Sin(s * 9);
                Pose(lean: -10, bounce: -Math.Abs(step) * 3, arms: (-80, -95), legs: (step * 22, -step * 22));
                (_mascotGaze.X, _mascotGaze.Y) = (6, -1);
            }
            else if (s < PeelYankAt)
            {
                double strain = Math.Sin(s * 40);
                Canvas.SetLeft(_mascot, grabLeft - 6 - strain * 3);
                Pose(lean: -22 + strain * 2, bounce: 0, arms: (-85, -100), legs: (-24, 18));
                _mascotEyes.ScaleY = 0.25;
                _mascotCone.ScaleX = _mascotCone.ScaleY = 1 + Math.Abs(strain) * 0.06;
            }
            else if (s < PeelSitAt)
            {
                double fly = Ease(Phase(s, PeelYankAt, PeelYankSeconds));
                Canvas.SetLeft(_mascot, grabLeft + (PeelLanded - grabLeft) * fly);
                offset = -Math.Sin(fly * Math.PI) * 50 + 30 * fly;
                Pose(lean: -75 * fly, bounce: 0, arms: (140, -140), legs: (-30, -50 * fly));
                _mascotEyes.ScaleX = _mascotEyes.ScaleY = 1.4;
            }
            else if (s < PeelUpAt)
            {
                Canvas.SetLeft(_mascot, PeelLanded);
                offset = 30;
                Pose(lean: -75 + Math.Sin(s * 6) * 3, bounce: 0, arms: (40, -40), legs: (-30, -50));
                _mascotEyes.ScaleY = 0.3;
                (_mascotGaze.X, _mascotGaze.Y) = (Math.Sin(s * 12) * 4, Math.Cos(s * 12) * 3);
            }
            else if (s < PeelCheerAt)
            {
                double up = Ease(Phase(s, PeelUpAt, PeelCheerAt - PeelUpAt));
                Canvas.SetLeft(_mascot, PeelLanded);
                offset = 30 * (1 - up);
                Pose(lean: -75 * (1 - up), bounce: 0, arms: (40, -40), legs: (-30 * (1 - up), -50 * (1 - up)));
            }
            else
            {
                Canvas.SetLeft(_mascot, PeelLanded);
                CheerDance(s);
            }
            if (s >= PeelSeconds) EndMascotTrick(MascotState.WalkOff);
            return offset;
        }
    }
}
