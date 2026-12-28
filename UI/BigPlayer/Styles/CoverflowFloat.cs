using System.Diagnostics;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double FlowGap = 30;
        private const double FlowRise = 5;
        private const double FlowMirrorHeight = FlowSize * 0.35;
        private const double FlowMirrorBlur = 5;
        private const double FlowMirrorRoom = 20;
        private const double FlowFloorWidth = 400;
        private const double FlowFloorHeight = 34;
        private const double FlowFloorOpacity = 0.9;
        private const double FlowSpare = 1;
        private const double FlowSwitchEarly = 0.75;
        private const int FlowPointsPerSecond = 20;
        private readonly DispatcherTimer _npFlowFloatTimer = new();
        private FloatPath _npFlowFloat = FloatPath.Resting;
        private bool _npFlowFloating;
        private int _npFlowLane;

        private static double FloatNow => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        private static Border FlowMirrorLayer(Border mirror)
        {
            mirror.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
            mirror.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
            mirror.Effect = new BlurEffect { Radius = FlowMirrorBlur };
            mirror.Opacity = 0.85;
            var layer = new Border
            {
                Width = FlowSize + 2 * FlowMirrorRoom, Height = FlowMirrorHeight + 2 * FlowMirrorRoom, ClipToBounds = true, IsHitTestVisible = false,
                CacheMode = new BitmapCache(), Child = mirror
            };
            Canvas.SetLeft(layer, -FlowMirrorRoom);
            Canvas.SetTop(layer, FlowSize + FlowGap - FlowMirrorRoom);
            return layer;
        }

        private static Ellipse FlowFloor()
        {
            var floor = new Ellipse
            {
                Width = FlowFloorWidth, Height = FlowFloorHeight, IsHitTestVisible = false, Opacity = FlowFloorOpacity,
                Fill = new RadialGradientBrush
                {
                    GradientStops =
                    {
                        new GradientStop(Color.FromArgb(235, 0, 0, 0), 0), new GradientStop(Color.FromArgb(150, 0, 0, 0), 0.45), new GradientStop(Color.FromArgb(0, 0, 0, 0), 1)
                    }
                }
            };
            Canvas.SetLeft(floor, (FlowSize - FlowFloorWidth) / 2);
            Canvas.SetTop(floor, FlowSize + (FlowGap - FlowFloorHeight) / 2);
            return floor;
        }

        private void UpdateFlowFloat(bool on)
        {
            if (on == _npFlowFloating) return;
            _npFlowFloating = on;
            _npFlowFloat = _npFlowFloat.Toward(on ? 1 : 0, FloatNow);
            StartFlowFloat();
        }

        private void MoveFlowLanes(int step)
        {
            if (step == 0) return;
            _npFlowLane += step;
            if (_npFlowFloating || FloatNow < _npFlowFloat.EndsAt) StartFlowFloat();
        }

        private void StartFlowFloat()
        {
            _npFlowFloatTimer.Stop();
            double now = FloatNow;
            bool changing = now < _npFlowFloat.EndsAt;
            if (!changing && !_npFlowFloating)
            {
                foreach (var card in _npFlowCards.Values) RestFlowCard(card);
                return;
            }
            double seconds = !changing ? FloatPath.Period : _npFlowFloat.EndsAt - now + (_npFlowFloating ? FlowSpare : 0);
            foreach (var (key, card) in _npFlowCards) FloatFlowCard(card, key + _npFlowLane, now, seconds, forever: !changing);
            if (!changing || !_npFlowFloating) return;
            _npFlowFloatTimer.Interval = TimeSpan.FromSeconds(seconds - FlowSwitchEarly);
            _npFlowFloatTimer.Start();
        }

        private static void RestFlowCard(FlowCard card)
        {
            foreach (var part in new Control[] { card.Shadow, card.Box, card.Mirror })
            {
                if (ElementComposition.GetElementVisual(part) is not { } visual) continue;
                visual.StopAnimation("Translation");
                visual.Translation = default;
            }
            if (ElementComposition.GetElementVisual(card.Floor) is not { } floor) return;
            floor.StopAnimation("Scale");
            floor.StopAnimation("Opacity");
            floor.Scale = new Vector3D(1, 1, 1);
            floor.Opacity = (float)FlowFloorOpacity;
        }

        private void FloatFlowCard(FlowCard card, int lane, double from, double seconds, bool forever)
        {
            if (ElementComposition.GetElementVisual(card.Box) is not { } box || ElementComposition.GetElementVisual(card.Shadow) is not { } shadow ||
                ElementComposition.GetElementVisual(card.Mirror) is not { } mirror || ElementComposition.GetElementVisual(card.Floor) is not { } floor) return;
            var compositor = box.Compositor;
            var lift = compositor.CreateVector3DKeyFrameAnimation();
            var sink = compositor.CreateVector3DKeyFrameAnimation();
            var scale = compositor.CreateVector3DKeyFrameAnimation();
            var fade = compositor.CreateScalarKeyFrameAnimation();
            var even = new LinearEasing();
            int points = Math.Max(2, (int)Math.Ceiling(seconds * FlowPointsPerSecond));
            for (int i = 0; i <= points; i++)
            {
                float at = (float)i / points;
                double up = FlowRise * _npFlowFloat.Height(from + seconds * i / points, lane);
                double size = 1 - up * 0.012;
                lift.InsertKeyFrame(at, new Vector3D(0, -up, 0), even);
                sink.InsertKeyFrame(at, new Vector3D(0, up, 0), even);
                scale.InsertKeyFrame(at, new Vector3D(size, size, 1), even);
                fade.InsertKeyFrame(at, (float)(FlowFloorOpacity - up * 0.02), even);
            }
            foreach (var motion in new KeyFrameAnimation[] { lift, sink, scale, fade })
            {
                motion.Duration = TimeSpan.FromSeconds(seconds);
                motion.IterationBehavior = forever ? AnimationIterationBehavior.Forever : AnimationIterationBehavior.Count;
            }
            floor.CenterPoint = new Vector3D(FlowFloorWidth / 2, FlowFloorHeight / 2, 0);
            box.StartAnimation("Translation", lift);
            shadow.StartAnimation("Translation", lift);
            mirror.StartAnimation("Translation", sink);
            floor.StartAnimation("Scale", scale);
            floor.StartAnimation("Opacity", fade);
        }
    }
}
