using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed class MascotRig(
            ScaleTransform facing, RotateTransform lean, TranslateTransform bounce, RotateTransform leftArm, RotateTransform rightArm,
            RotateTransform leftLeg, RotateTransform rightLeg, ScaleTransform cone, ScaleTransform eyes, TranslateTransform gaze, Canvas brows)
        {
            public MascotRig() : this(new(), new(), new(), new(), new(), new(), new(), new(), new(), new(), new()) { }

            public ScaleTransform Facing { get; } = facing;
            public RotateTransform Lean { get; } = lean;
            public TranslateTransform Bounce { get; } = bounce;
            public RotateTransform LeftArm { get; } = leftArm;
            public RotateTransform RightArm { get; } = rightArm;
            public RotateTransform LeftLeg { get; } = leftLeg;
            public RotateTransform RightLeg { get; } = rightLeg;
            public ScaleTransform Cone { get; } = cone;
            public ScaleTransform Eyes { get; } = eyes;
            public TranslateTransform Gaze { get; } = gaze;
            public Canvas Brows { get; } = brows;
            public Control? ConeView { get; set; }
            public Control? HeartView { get; set; }
            public Control? PumpkinView { get; set; }
            public Control? EarsView { get; set; }

            public void Pose(double lean, double bounce, (double Left, double Right) arms, (double Left, double Right) legs)
            {
                Lean.Angle = lean;
                Bounce.Y = bounce;
                LeftArm.Angle = arms.Left;
                RightArm.Angle = arms.Right;
                LeftLeg.Angle = legs.Left;
                RightLeg.Angle = legs.Right;
            }
        }

        private static Canvas BuildMascotFigure(MascotRig rig, Control? behind, Control? face, Control? overBody = null)
        {
            var dark = new SolidColorBrush(Color.Parse("#16171A"));
            var figure = new Canvas
            {
                Width = MascotWidth, Height = MascotHeight, RenderTransformOrigin = new RelativePoint(0.5, 0.94, RelativeUnit.Relative),
                RenderTransform = new TransformGroup { Children = { rig.Facing, rig.Lean, rig.Bounce } }
            };
            if (behind != null) figure.Children.Add(behind);
            var limbs = new SolidColorBrush(Color.Parse("#8A9098"));
            figure.Children.Add(Limb(rig.LeftLeg, 76, 180, 10, 44, limbs, foot: true));
            figure.Children.Add(Limb(rig.RightLeg, 124, 180, 10, 44, limbs, foot: true));

            figure.Children.Add(Place(new Rectangle
            {
                Width = CabinetWidth, Height = CabinetHeight, RadiusX = 14, RadiusY = 14, Stroke = new SolidColorBrush(Color.Parse("#0C0D0F")), StrokeThickness = 3,
                Fill = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Color.Parse("#4A4E55"), 0), new GradientStop(Color.Parse("#2A2C30"), 0.55), new GradientStop(Color.Parse("#1A1B1E"), 1) }
                }
            }, CabinetLeft, CabinetTop));
            figure.Children.Add(Place(new Rectangle
            {
                Width = CabinetWidth - 16, Height = CabinetHeight - 16, RadiusX = 9, RadiusY = 9, Stroke = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)), StrokeThickness = 1
            }, CabinetLeft + 8, CabinetTop + 8));
            foreach (var (x, y) in new[] { (16.0, 16.0), (CabinetWidth - 22, 16.0), (16.0, CabinetHeight - 22), (CabinetWidth - 22, CabinetHeight - 22) })
                figure.Children.Add(Place(new Ellipse { Width = 6, Height = 6, Fill = new SolidColorBrush(Color.Parse("#70767E")) }, CabinetLeft + x, CabinetTop + y));

            var cone = new Canvas { Width = 92, Height = 92, RenderTransformOrigin = RelativePoint.Center, RenderTransform = rig.Cone };
            cone.Children.Add(new Ellipse
            {
                Width = 92, Height = 92, Stroke = new SolidColorBrush(Color.Parse("#70767E")), StrokeThickness = 4,
                Fill = new RadialGradientBrush
                {
                    GradientStops = { new GradientStop(Color.Parse("#34363B"), 0), new GradientStop(Color.Parse("#141518"), 0.85), new GradientStop(Color.Parse("#0B0B0D"), 1) }
                }
            });
            foreach (double ring in new[] { 70.0, 50.0 })
                cone.Children.Add(Place(new Ellipse { Width = ring, Height = ring, Stroke = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), StrokeThickness = 1 },
                    (92 - ring) / 2, (92 - ring) / 2));
            cone.Children.Add(Place(new Ellipse
            {
                Width = 28, Height = 28,
                Fill = new RadialGradientBrush { GradientStops = { new GradientStop(Color.Parse("#8A9098"), 0), new GradientStop(Color.Parse("#40444A"), 1) } }
            }, 32, 32));
            figure.Children.Add(Place(cone, 54, 100));
            var heart = HeartMouth(rig.Cone);
            figure.Children.Add(Place(heart, 54, 104));
            rig.ConeView = cone;
            rig.HeartView = heart;
            if (overBody != null) figure.Children.Add(overBody);

            var eyes = new Canvas { Width = 70, Height = 30, RenderTransformOrigin = RelativePoint.Center, RenderTransform = rig.Eyes };
            var pupils = new Canvas { Width = 70, Height = 30, RenderTransform = rig.Gaze };
            foreach (double x in new[] { 6.0, 40.0 })
            {
                eyes.Children.Add(Place(new Ellipse { Width = 24, Height = 28, Fill = Brushes.White }, x, 0));
                pupils.Children.Add(Place(new Ellipse { Width = 11, Height = 14, Fill = dark }, x + 9, 9));
                pupils.Children.Add(Place(new Ellipse { Width = 4, Height = 4, Fill = Brushes.White }, x + 15, 11));
            }
            eyes.Children.Add(pupils);
            figure.Children.Add(Place(eyes, 65, 58));
            foreach (var (from, to) in new[] { (new Point(4, -6), new Point(30, 4)), (new Point(40, 4), new Point(66, -6)) })
                rig.Brows.Children.Add(new Line { StartPoint = from, EndPoint = to, Stroke = dark, StrokeThickness = 6, StrokeLineCap = PenLineCap.Round });
            figure.Children.Add(Place(rig.Brows, 65, 58));
            if (face != null) figure.Children.Add(face);
            var pumpkin = PumpkinHat();
            figure.Children.Add(Place(pumpkin, 38, -42));
            var ears = BunnyEars();
            figure.Children.Add(Place(ears, 52, -66));
            rig.PumpkinView = pumpkin;
            rig.EarsView = ears;
            figure.Children.Add(Limb(rig.LeftArm, 24, 110, 8, 46, limbs, foot: false));
            figure.Children.Add(Limb(rig.RightArm, 176, 110, 8, 46, limbs, foot: false));
            return figure;
        }
    }
}
