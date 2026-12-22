using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double TreeWidth = 240;
        private const double TreeHeight = 330;
        private const double TreeLeft = MascotStageWidth - TreeWidth;
        private const double TreeTop = StageCover - TreeHeight + 12;
        private const double TreeCentre = TreeWidth / 2;
        private const double TreeStarTop = 33;
        private const double DecorateArmLength = 50;
        private const double DecorateTiptoe = 8;
        private static readonly Point[] TreeFreeSpots = [new(154, 145), new(140, 160), new(168, 170), new(150, 180), new(172, 194)];
        private const double DecorateSeconds = 6.2;
        private const double StarSeconds = 4.6;
        private const double StarReach = -64;
        private const double StarJump = 110;
        private static readonly (double Apex, double Bottom, double Half)[] TreeTiers = [(150, 290, 108), (88, 214, 86), (34, 136, 62)];
        private static readonly string[] TreeLightColors = ["#FF5A5F", "#FFD166", "#4CC9F0", "#06D6A0", "#C77DFF"];
        private static readonly string[] TreeBaubleColors = ["#E53935", "#FDD835", "#1E88E5", "#8E24AA"];

        private readonly Canvas _mascotTree = new() { Width = TreeWidth, Height = TreeHeight, IsVisible = false, IsHitTestVisible = false };
        private readonly List<(Ellipse Halo, Ellipse Bulb, double Speed, double Phase)> _treeLights = [];
        private readonly List<Control> _treeAdded = [];
        private readonly RotateTransform _treeStarTurn = new();
        private readonly ScaleTransform _treeStarPulse = new();
        private readonly Ellipse _treeStarGlow = TreeStarGlow();
        private readonly Canvas _propBauble = new() { Width = 18, Height = 24, IsVisible = false };
        private bool _mascotTreeDay;
        private bool _decorateStar;
        private bool _decorateHung;
        private double _decorateArm = -150;
        private double _decorateReach;
        private Point _decorateSpot;
        private double _starTapAt = -1;

        private static Ellipse TreeStarGlow() => new()
        {
            Width = 90, Height = 90,
            Fill = new RadialGradientBrush { GradientStops = { new GradientStop(Color.FromArgb(150, 255, 214, 90), 0), new GradientStop(Color.FromArgb(0, 255, 200, 60), 1) } }
        };

        private static IBrush TreeBrush(string hex) => new SolidColorBrush(Color.Parse(hex));

        private static StreamGeometry TreePath(FormattableString path) => StreamGeometry.Parse(path.ToString(CultureInfo.InvariantCulture));

        private static Point Bend(Point a, Point c, Point b, double t) =>
            new((1 - t) * (1 - t) * a.X + 2 * (1 - t) * t * c.X + t * t * b.X, (1 - t) * (1 - t) * a.Y + 2 * (1 - t) * t * c.Y + t * t * b.Y);

        private void BuildMascotTree(Canvas figure)
        {
            const double cx = TreeCentre;
            _mascotTree.Children.Add(Place(new Ellipse { Width = 200, Height = 26, Fill = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)) }, cx - 100, TreeHeight - 16));
            _mascotTree.Children.Add(Place(new Border
            {
                Width = 30, Height = 40, CornerRadius = new CornerRadius(3),
                Background = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Color.Parse("#7B5A44"), 0), new GradientStop(Color.Parse("#4E342E"), 1) }
                }
            }, cx - 15, TreeHeight - 50));
            var snow = TreeBrush("#F4F4F2");
            var wire = TreeBrush("#26332A");
            int bulb = 0;
            foreach (var (apex, bottom, half) in TreeTiers)
            {
                double mid = apex + (bottom - apex) * 0.45;
                _mascotTree.Children.Add(new Avalonia.Controls.Shapes.Path
                {
                    Data = TreePath($"M{cx},{apex} C{cx + half * 0.35},{mid} {cx + half * 0.8},{bottom - 18} {cx + half},{bottom - 4} Q{cx + half * 0.5},{bottom + 10} {cx},{bottom + 6} Q{cx - half * 0.5},{bottom + 10} {cx - half},{bottom - 4} C{cx - half * 0.8},{bottom - 18} {cx - half * 0.35},{mid} {cx},{apex} Z"),
                    Fill = new LinearGradientBrush
                    {
                        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0.3, RelativeUnit.Relative),
                        GradientStops = { new GradientStop(Color.Parse("#43A047"), 0), new GradientStop(Color.Parse("#2E7D32"), 0.55), new GradientStop(Color.Parse("#1B5E20"), 1) }
                    }
                });
                _mascotTree.Children.Add(new Avalonia.Controls.Shapes.Path
                {
                    Data = TreePath($"M{cx - half + 4},{bottom - 6} Q{cx - half * 0.5},{bottom + 6} {cx},{bottom + 2} Q{cx + half * 0.5},{bottom + 6} {cx + half - 4},{bottom - 6}"),
                    Stroke = snow, StrokeThickness = 7, StrokeLineCap = PenLineCap.Round, Opacity = 0.9
                });
                var from = new Point(cx - half * 0.62, apex + (bottom - apex) * 0.42);
                var to = new Point(cx + half * 0.78, apex + (bottom - apex) * 0.8);
                var sag = new Point(cx - half * 0.05, apex + (bottom - apex) * 0.88);
                _mascotTree.Children.Add(new Avalonia.Controls.Shapes.Path { Data = TreePath($"M{from.X},{from.Y} Q{sag.X},{sag.Y} {to.X},{to.Y}"), Stroke = wire, StrokeThickness = 1.6 });
                int count = (int)Math.Round(half / 18);
                for (int i = 0; i <= count; i++)
                {
                    var at = Bend(from, sag, to, i / (double)count);
                    var color = Color.Parse(TreeLightColors[bulb++ % TreeLightColors.Length]);
                    var halo = new Ellipse
                    {
                        Width = 26, Height = 26,
                        Fill = new RadialGradientBrush { GradientStops = { new GradientStop(Color.FromArgb(150, color.R, color.G, color.B), 0), new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1) } }
                    };
                    var light = new Ellipse { Width = 8, Height = 10, Fill = new SolidColorBrush(color) };
                    _mascotTree.Children.Add(Place(halo, at.X - 13, at.Y - 11));
                    _mascotTree.Children.Add(Place(light, at.X - 4, at.Y - 3));
                    _treeLights.Add((halo, light, 1.1 + Random.Shared.NextDouble() * 1.6, Random.Shared.NextDouble() * Math.PI * 2));
                }
            }
            int shade = 0;
            foreach (var (x, y) in new[] { (cx - 52, 248.0), (cx + 40, 262.0), (cx + 6, 186.0), (cx - 38, 176.0), (cx + 28, 116.0), (cx - 14, 96.0), (cx + 74, 230.0), (cx - 80, 270.0) })
                _mascotTree.Children.Add(Place(TreeBauble(TreeBaubleColors[shade++ % TreeBaubleColors.Length]), x - 9, y - 11));
            _treeStarGlow.RenderTransform = _treeStarPulse;
            _mascotTree.Children.Add(Place(_treeStarGlow, cx - 45, TreeStarTop - 45));
            var star = new Polygon
            {
                Fill = TreeBrush("#FFD54F"), Stroke = TreeBrush("#F9A825"), StrokeThickness = 2, StrokeJoin = PenLineJoin.Round,
                Width = 52, Height = 52, RenderTransformOrigin = RelativePoint.Center, RenderTransform = _treeStarTurn
            };
            for (int i = 0; i < 10; i++)
            {
                double r = i % 2 == 0 ? 24 : 10, angle = -Math.PI / 2 + i * Math.PI / 5;
                star.Points.Add(new Point(26 + Math.Cos(angle) * r, 26 + Math.Sin(angle) * r));
            }
            _mascotTree.Children.Add(Place(star, cx - 26, TreeStarTop - 26));
            AddPresent(cx - 96, 52, 40, "#C62828", "#FFD166");
            AddPresent(cx + 36, 44, 50, "#3949AB", "#F4F4F2");
            AddPresent(cx - 30, 36, 28, "#00897B", "#FF5A5F");
            _npStage.Children.Insert(0, Place(_mascotTree, TreeLeft, TreeTop));

            _propBauble.Children.Add(TreeBauble("#E53935"));
            figure.Children.Add(_propBauble);
        }

        private static Canvas TreeBauble(string hex)
        {
            var color = Color.Parse(hex);
            return new Canvas
            {
                Width = 18, Height = 24,
                Children =
                {
                    Place(new Rectangle { Width = 5, Height = 4, Fill = TreeBrush("#BDBDBD") }, 6.5, 2),
                    Place(new Ellipse
                    {
                        Width = 16, Height = 16,
                        Fill = new RadialGradientBrush
                        {
                            Center = new RelativePoint(0.35, 0.3, RelativeUnit.Relative), GradientOrigin = new RelativePoint(0.35, 0.3, RelativeUnit.Relative),
                            GradientStops = { new GradientStop(Colors.White, 0), new GradientStop(color, 0.35), new GradientStop(color, 0.8), new GradientStop(Color.FromRgb(40, 30, 40), 1.2) }
                        }
                    }, 1, 6)
                }
            };
        }

        private void AddPresent(double x, double width, double height, string box, string ribbon)
        {
            double y = TreeHeight - 6 - height;
            var tie = TreeBrush(ribbon);
            _mascotTree.Children.Add(Place(new Border { Width = width, Height = height, CornerRadius = new CornerRadius(3), Background = TreeBrush(box), BoxShadow = BoxShadows.Parse("0 3 6 0 #50000000") }, x, y));
            _mascotTree.Children.Add(Place(new Rectangle { Width = 7, Height = height, Fill = tie }, x + width / 2 - 3.5, y));
            _mascotTree.Children.Add(Place(new Rectangle { Width = width, Height = 6, Fill = tie }, x, y + height * 0.35));
            _mascotTree.Children.Add(Place(new Ellipse { Width = 14, Height = 10, Fill = tie }, x + width / 2 - 15, y - 7));
            _mascotTree.Children.Add(Place(new Ellipse { Width = 14, Height = 10, Fill = tie }, x + width / 2 + 1, y - 7));
        }

        private static bool IsTreeDay(DateTime now) => now is { Month: 12, Day: 24 or 25 };

        private void ApplyMascotTree(bool shown)
        {
            if (!_mascotTreeDay && _treeAdded.Count > 0)
            {
                foreach (var added in _treeAdded) _mascotTree.Children.Remove(added);
                _treeAdded.Clear();
            }
            bool visible = shown && _mascotTreeDay;
            if (_mascotTree.IsVisible != visible) _mascotTree.IsVisible = visible;
        }

        private void StepTreeLights(double t)
        {
            if (!_mascotTree.IsVisible) return;
            foreach (var (halo, light, speed, phase) in _treeLights)
            {
                double glow = 0.5 + 0.5 * Math.Sin(t * speed + phase);
                halo.Opacity = 0.25 + 0.75 * glow;
                light.Opacity = 0.65 + 0.35 * glow;
            }
            double since = _starTapAt < 0 ? 99 : t - _starTapAt;
            _treeStarTurn.Angle = since < 2 ? 20 * Math.Sin(since * 14) * Math.Exp(-since * 2.4) : 0;
            _treeStarGlow.Opacity = since < 2 ? 1 : 0.75 + 0.25 * Math.Sin(t * 1.3);
            _treeStarPulse.ScaleX = _treeStarPulse.ScaleY = since < 2 ? 1 + 0.5 * Math.Exp(-since * 2) : 1;
        }

        private void StartMascotDecorate()
        {
            var free = TreeFreeSpots.Where(spot => !_treeAdded.Any(added => Canvas.GetLeft(added) + 9 == spot.X && Canvas.GetTop(added) + 11 == spot.Y)).ToArray();
            _decorateStar = free.Length == 0 || Random.Shared.NextDouble() < 0.35;
            _decorateHung = false;
            if (_decorateStar) return;
            _decorateSpot = free[Random.Shared.Next(free.Length)];
            double shoulderY = MascotOffsetTop() - DecorateTiptoe + RightShoulder.Y - TreeTop;
            double angle = -Math.Acos(Math.Clamp((_decorateSpot.Y - shoulderY) / DecorateArmLength, -1, 1));
            _decorateArm = angle * 180 / Math.PI;
            double handX = RightShoulder.X - Math.Sin(angle) * DecorateArmLength;
            _decorateReach = TreeLeft + _decorateSpot.X - handX - MascotRightSpot;
        }

        private double DecorateLength() => _decorateStar ? StarSeconds : DecorateSeconds;

        private double StepMascotDecorate(double s) => _decorateStar ? StepMascotStar(s) : StepMascotBauble(s);

        private double StepMascotBauble(double s)
        {
            _mascotFacing.ScaleX = 1;
            double reach = _decorateReach * Ease(Phase(s, 0, 0.6)) * (1 - 0.8 * Ease(Phase(s, 3.0, 1.4))) * (1 - Ease(Phase(s, DecorateSeconds - 0.6, 0.6)));
            Canvas.SetLeft(_mascot, MascotSpot + reach);
            double offset = 0;
            if (s < 1.2)
            {
                double walk = Math.Sin(s * 12);
                Pose(lean: 0, bounce: s < 0.6 ? -Math.Abs(walk) * 4 : 0, arms: (25, 30), legs: s < 0.6 ? (walk * 20, -walk * 20) : (0, 0));
                (_mascotGaze.X, _mascotGaze.Y) = (6, -6);
                Center(_propBauble, Hand(true, 30, DecorateArmLength));
            }
            else if (s < 2.6)
            {
                double lift = Ease(Phase(s, 1.2, 1.2));
                double arm = 30 + (_decorateArm - 30) * lift;
                offset = -DecorateTiptoe * lift;
                Pose(lean: -4 * lift, bounce: 0, arms: (25 + 20 * lift, arm), legs: (0, 0));
                (_mascotGaze.X, _mascotGaze.Y) = (6, -8);
                if (!_decorateHung) Center(_propBauble, Hand(true, arm, DecorateArmLength));
                if (s >= 2.4 && !_decorateHung) HangBauble();
            }
            else if (s < 3.0)
            {
                double down = Ease(Phase(s, 2.6, 0.4));
                Pose(lean: 0, bounce: 0, arms: (45 - 20 * down, _decorateArm + (30 - _decorateArm) * down), legs: (0, 0));
                (_mascotGaze.X, _mascotGaze.Y) = (6, -6);
            }
            else if (s < DecorateSeconds - 0.6)
            {
                double admire = s - 3.0;
                if (admire < 1.4)
                {
                    double step = Math.Sin(admire * 12);
                    Pose(lean: 0, bounce: -Math.Abs(step) * 3, arms: (25, -25), legs: (-step * 16, step * 16));
                }
                else CheerDance(admire);
                (_mascotGaze.X, _mascotGaze.Y) = (6, -7);
                _mascotEyes.ScaleY = 0.8;
                for (int i = 0; i < _glyphSparkles.Count; i++)
                {
                    var sparkle = _glyphSparkles[i];
                    sparkle.IsVisible = true;
                    sparkle.Opacity = Math.Max(0, Math.Sin(admire * 5 + i * 2.1));
                    Canvas.SetLeft(sparkle, 150 + i * 40);
                    Canvas.SetTop(sparkle, -40 - i * 50 + (i % 2) * 30);
                }
            }
            else
            {
                double walk = Math.Sin(s * 12);
                Pose(lean: 0, bounce: -Math.Abs(walk) * 4, arms: (25, -25), legs: (walk * 20, -walk * 20));
            }
            return offset;
        }

        private void HangBauble()
        {
            _decorateHung = true;
            var spot = _decorateSpot;
            var bauble = TreeBauble(TreeBaubleColors[Random.Shared.Next(TreeBaubleColors.Length)]);
            int star = _mascotTree.Children.IndexOf(_treeStarGlow);
            _mascotTree.Children.Insert(Math.Max(0, star), Place(bauble, spot.X - 9, spot.Y - 11));
            _treeAdded.Add(bauble);
        }

        private double StepMascotStar(double s)
        {
            _mascotFacing.ScaleX = 1;
            double reach = StarReach * Ease(Phase(s, 0, 0.6)) * (1 - Ease(Phase(s, StarSeconds - 0.6, 0.6)));
            Canvas.SetLeft(_mascot, MascotSpot + reach);
            double offset = 0;
            if (s < 0.6)
            {
                double walk = Math.Sin(s * 12);
                Pose(lean: 0, bounce: -Math.Abs(walk) * 4, arms: (25, -25), legs: (walk * 20, -walk * 20));
                (_mascotGaze.X, _mascotGaze.Y) = (5, -8);
            }
            else if (s < 1.0)
            {
                double crouch = Math.Sin(Phase(s, 0.6, 0.4) * Math.PI / 2);
                Pose(lean: -3, bounce: 10 * crouch, arms: (40, 40), legs: (0, 0));
                (_mascotGaze.X, _mascotGaze.Y) = (5, -9);
            }
            else if (s < 1.9)
            {
                double jump = Math.Sin(Phase(s, 1.0, 0.9) * Math.PI);
                offset = -StarJump * jump;
                Pose(lean: -6, bounce: 0, arms: (60, -170), legs: (-15 * jump, 15 * jump));
                (_mascotGaze.X, _mascotGaze.Y) = (5, -9);
                _mascotShadow.Opacity = 1 - 0.6 * jump;
                if (s >= 1.45 && !_decorateHung)
                {
                    _decorateHung = true;
                    _starTapAt = TreeClock();
                }
            }
            else if (s < StarSeconds - 0.6)
            {
                double land = s - 1.9;
                if (land < 0.3) Pose(lean: 0, bounce: 8 * Math.Sin(land / 0.3 * Math.PI), arms: (40, -40), legs: (-10, 10));
                else CheerDance(land);
                (_mascotGaze.X, _mascotGaze.Y) = (5, -9);
                _mascotEyes.ScaleX = _mascotEyes.ScaleY = 1.2;
            }
            else
            {
                double walk = Math.Sin(s * 12);
                Pose(lean: 0, bounce: -Math.Abs(walk) * 4, arms: (25, -25), legs: (walk * 20, -walk * 20));
            }
            return offset;
        }

        private static double TreeClock() => (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;
    }
}
