using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double FlowShare = 0.45;
        private const double BackdropCacheScale = 0.25;
        private const int MotionPathPoints = 12;
        private readonly Image _npBackdropFlow = new() { Stretch = Stretch.UniformToFill, IsVisible = false, IsHitTestVisible = false };
        private readonly Panel _npBackdropGroup = new();
        private BackgroundMotion _npMotion;
        private Size _npMotionSize;

        private sealed record MotionPlan(double Scale, double ScaleSwing, double ScaleSeconds, double Turn, double TurnSeconds, double Reach, double PathSeconds,
            bool Backwards);

        private static readonly MotionPlan DriftPlan = new(1.14, 0.04, 47, 0.012, 61, 0.2, 57, false);
        private static readonly MotionPlan WaterPlan = new(1.16, 0.04, 19, 0.014, 23, 0.25, 25, false);
        private static readonly MotionPlan FlowPlan = new(1.24, 0.06, 23, -0.02, 31, 0.32, 21, true);

        private void BuildBackdropMotion()
        {
            _npBackdropGroup.Children.Add(_npBackdrop);
            _npBackdropGroup.Children.Add(_npBackdropFlow);
            _npBackdrop.PropertyChanged += (_, e) =>
            {
                if (e.Property == Image.SourceProperty) _npBackdropFlow.Source = _npBackdrop.Source;
            };
            _npBackdropLayer.SizeChanged += (_, e) =>
            {
                if (_npMotion == BackgroundMotion.Off || e.NewSize == _npMotionSize) return;
                StartBackdropMotion();
            };
        }

        private void SetBackdropMotion(BackgroundMotion motion)
        {
            _owner.NowPlayingBackgroundMotion = motion;
            UpdateStageMotion();
        }

        private void UpdateBackdropMotion(BackgroundMotion motion)
        {
            if (motion == _npMotion) return;
            _npMotion = motion;
            _npBackdropFlow.IsVisible = motion == BackgroundMotion.Underwater;
            BlendBackdrops(0);
            if (motion == BackgroundMotion.Off)
            {
                foreach (var image in new Control[] { _npBackdrop, _npBackdropOld, _npBackdropFlow }) StopMotion(image);
                return;
            }
            StartBackdropMotion();
        }

        private void StartBackdropMotion()
        {
            _npMotionSize = _npBackdropLayer.Bounds.Size;
            if (_npMotionSize.Width <= 0 || _npMotionSize.Height <= 0) return;
            bool water = _npMotion == BackgroundMotion.Underwater;
            var plan = water ? WaterPlan : DriftPlan;
            foreach (var image in new Control[] { _npBackdrop, _npBackdropOld }) StartMotion(image, plan);
            if (water) StartMotion(_npBackdropFlow, FlowPlan);
            else StopMotion(_npBackdropFlow);
        }

        private static void StopMotion(Control image)
        {
            if (ElementComposition.GetElementVisual(image) is not { } visual) return;
            visual.StopAnimation("Scale");
            visual.StopAnimation("RotationAngle");
            visual.StopAnimation("CenterPoint");
            visual.Scale = new Vector3D(1, 1, 1);
            visual.RotationAngle = 0;
        }

        private void StartMotion(Control image, MotionPlan plan)
        {
            if (ElementComposition.GetElementVisual(image) is not { } visual) return;
            var compositor = visual.Compositor;
            double width = _npMotionSize.Width, height = _npMotionSize.Height;

            var scale = compositor.CreateVector3DKeyFrameAnimation();
            scale.InsertKeyFrame(0, new Vector3D(plan.Scale - plan.ScaleSwing, plan.Scale - plan.ScaleSwing, 1), new SineEaseInOut());
            scale.InsertKeyFrame(0.5f, new Vector3D(plan.Scale + plan.ScaleSwing, plan.Scale + plan.ScaleSwing, 1), new SineEaseInOut());
            scale.InsertKeyFrame(1, new Vector3D(plan.Scale - plan.ScaleSwing, plan.Scale - plan.ScaleSwing, 1), new SineEaseInOut());
            scale.Duration = TimeSpan.FromSeconds(plan.ScaleSeconds);
            scale.IterationBehavior = AnimationIterationBehavior.Forever;

            var turn = compositor.CreateScalarKeyFrameAnimation();
            turn.InsertKeyFrame(0, (float)-plan.Turn, new SineEaseInOut());
            turn.InsertKeyFrame(0.5f, (float)plan.Turn, new SineEaseInOut());
            turn.InsertKeyFrame(1, (float)-plan.Turn, new SineEaseInOut());
            turn.Duration = TimeSpan.FromSeconds(plan.TurnSeconds);
            turn.IterationBehavior = AnimationIterationBehavior.Forever;

            var center = compositor.CreateVector3DKeyFrameAnimation();
            for (int i = 0; i <= MotionPathPoints; i++)
            {
                double angle = 2 * Math.PI * i / MotionPathPoints * (plan.Backwards ? -1 : 1);
                var point = new Vector3D(width * (0.5 + plan.Reach * Math.Cos(angle)), height * (0.5 + plan.Reach * Math.Sin(angle)), 0);
                center.InsertKeyFrame((float)i / MotionPathPoints, point, new LinearEasing());
            }
            center.Duration = TimeSpan.FromSeconds(plan.PathSeconds);
            center.IterationBehavior = AnimationIterationBehavior.Forever;

            visual.StartAnimation("Scale", scale);
            visual.StartAnimation("RotationAngle", turn);
            visual.StartAnimation("CenterPoint", center);
        }
    }
}
