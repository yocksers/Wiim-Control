using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double MustacheWidth = 104;
        private const double MustacheTop = 84;

        private readonly MascotRig _rivalRig = new();
        private readonly Canvas _rival = new() { Width = MascotWidth, Height = MascotHeight, IsVisible = false, IsHitTestVisible = false };
        private readonly Canvas _rivalSantaHat = SantaHat();
        private readonly Canvas _rivalPartyHat = PartyHat();
        private readonly Path _rivalMustache = new()
        {
            Data = Geometry.Parse("M42,6 C36,1 26,2 20,8 C15,13 9,14 5,10 C2,7 3,2 6,1 C2,1 -1,7 2,13 C7,21 18,22 28,18 C34,16 39,13 42,13 " +
                                  "C45,13 50,16 56,18 C66,22 77,21 82,13 C85,7 82,1 78,1 C81,2 82,7 79,10 C75,14 69,13 64,8 C58,2 48,1 42,6 Z"),
            Fill = new SolidColorBrush(Color.Parse("#0A0A0B")), Stroke = new SolidColorBrush(Color.Parse("#8A9098")), StrokeThickness = 1.8,
            Width = MustacheWidth, Height = 28, Stretch = Stretch.Fill
        };

        private void BuildRival()
        {
            _rival.Children.Add(Place(new Ellipse { Width = 130, Height = 16, Fill = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)) }, MascotShadowLeft, MascotShadowTop));
            var figure = BuildMascotFigure(_rivalRig, null, Place(_rivalMustache, (MascotWidth - MustacheWidth) / 2, MustacheTop), _rivalSheet);
            AddSeasonHats(figure, _rivalSantaHat, _rivalPartyHat);
            _rival.Children.Add(figure);
        }

        private void ResetRival(bool facingLeft)
        {
            CheckMascotSeason();
            _rivalSantaHat.IsVisible = _mascotChristmas;
            _rivalPartyHat.IsVisible = _mascotNewYearsEve;
            ApplyHolidayLooks();
            _rivalRig.Facing.ScaleX = facingLeft ? -1 : 1;
            _rivalRig.Pose(lean: 0, bounce: 0, arms: (20, -20), legs: (0, 0));
            RivalFace();
        }

        private void RivalFace(double eyes = 1, double squint = 1, double lookX = 5, double lookY = 0)
        {
            _rivalRig.Eyes.ScaleX = eyes;
            _rivalRig.Eyes.ScaleY = eyes * squint;
            _rivalRig.Gaze.X = lookX;
            _rivalRig.Gaze.Y = lookY;
            _rivalRig.Brows.IsVisible = true;
            _rivalRig.Cone.ScaleX = _rivalRig.Cone.ScaleY = 1;
        }

        private void RivalWalk(double s, double dir, double speed = 9)
        {
            double stride = Math.Sin(s * speed);
            _rivalRig.Facing.ScaleX = dir;
            _rivalRig.Pose(lean: 4 * dir, bounce: -Math.Abs(stride) * 4, arms: (stride * 25, stride * 25), legs: Run(s, speed, 28));
        }

        private void RivalRun(double s, double dir, double lean = 16)
        {
            double stride = Math.Sin(s * 24);
            _rivalRig.Facing.ScaleX = dir;
            _rivalRig.Pose(lean: lean * dir, bounce: -Math.Abs(stride) * 8, arms: (-60 + stride * 50, 60 - stride * 50), legs: Run(s, 24, 45));
        }
    }
}
