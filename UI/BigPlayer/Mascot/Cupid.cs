using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double CupidSize = 0.34;
        private const double CupidSpeed = 160;
        private const double CupidHeight = 58;
        private const double CupidMargin = 80;
        private const double CupidPause = 2.4;
        private const double CupidDraw = 0.6;
        private const double CupidFlight = 0.55;
        private const double CupidPop = 0.7;
        private const double CupidShotReach = 460;
        private const double CupidTrailEvery = 0.22;
        private const double CupidTrailLife = 1.2;
        private const int CupidTrailHearts = 8;
        private const int CupidPopHearts = 6;
        private static readonly Point CupidBow = new(214, 112);
        private static readonly Geometry SmallHeart = Geometry.Parse("M10,18 C4,13 0,10 0,5 C0,2 2.4,0 5,0 C7,0 9,1.3 10,3 C11,1.3 13,0 15,0 C17.6,0 20,2 20,5 C20,10 16,13 10,18 Z");

        private readonly MascotRig _cupidRig = new();
        private readonly Canvas _cupid = new() { Width = MascotWidth, Height = MascotHeight, IsVisible = false, IsHitTestVisible = false, RenderTransformOrigin = RelativePoint.Center };
        private readonly ScaleTransform _cupidScale = new();
        private readonly ScaleTransform _cupidWingLeft = new();
        private readonly ScaleTransform _cupidWingRight = new();
        private readonly Polyline _cupidString = new() { Stroke = new SolidColorBrush(Color.Parse("#F0F0F0")), StrokeThickness = 3 };
        private readonly Canvas _cupidHeldArrow = CupidArrow();
        private readonly Canvas _cupidFlyingArrow = CupidArrow();
        private readonly ScaleTransform _cupidArrowScale = new();
        private readonly List<(Path Heart, ScaleTransform Size)> _cupidTrail = [];
        private readonly List<Path> _cupidPops = [];
        private readonly double[] _cupidTrailBorn = new double[CupidTrailHearts];
        private readonly Point[] _cupidTrailAt = new Point[CupidTrailHearts];
        private double _cupidX = double.NaN;
        private double _cupidDir = 1;
        private double _cupidLast;
        private double _cupidNextShot;
        private double _cupidShotAt = -1;
        private double _cupidTrailLast;
        private int _cupidTrailNext;
        private Point _cupidShotFrom;
        private double _cupidShotDir = 1;

        private void BuildCupid()
        {
            var wings = new Canvas();
            wings.Children.Add(Place(CupidWing(_cupidWingLeft, left: true), -64, 26));
            wings.Children.Add(Place(CupidWing(_cupidWingRight, left: false), 154, 26));
            var figure = BuildMascotFigure(_cupidRig, wings, null);
            _cupid.Children.Add(figure);
            var bow = new Canvas();
            bow.Children.Add(new Path { Data = Geometry.Parse("M0,-70 Q46,0 0,70"), Stroke = new SolidColorBrush(Color.Parse("#5A3219")), StrokeThickness = 13, StrokeLineCap = PenLineCap.Round });
            bow.Children.Add(new Path { Data = Geometry.Parse("M0,-70 Q46,0 0,70"), Stroke = new SolidColorBrush(Color.Parse("#C4803E")), StrokeThickness = 7, StrokeLineCap = PenLineCap.Round });
            bow.Children.Add(_cupidString);
            bow.Children.Add(_cupidHeldArrow);
            _cupid.Children.Add(Place(bow, CupidBow.X, CupidBow.Y));
            _cupid.RenderTransform = _cupidScale;
            _cupidFlyingArrow.IsVisible = false;
            _cupidFlyingArrow.RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Relative);
            _cupidFlyingArrow.RenderTransform = _cupidArrowScale;
            var pink = new SolidColorBrush(Color.Parse("#FF6E96"));
            for (int i = 0; i < CupidTrailHearts; i++)
            {
                var size = new ScaleTransform();
                var heart = new Path { Data = SmallHeart, Fill = pink, IsVisible = false, RenderTransformOrigin = RelativePoint.Center, RenderTransform = size };
                _cupidTrail.Add((heart, size));
                _seasonOverlay.Children.Add(heart);
            }
            var red = new SolidColorBrush(Color.Parse("#E5383B"));
            for (int i = 0; i < CupidPopHearts; i++)
            {
                var heart = new Path { Data = SmallHeart, Fill = red, IsVisible = false, RenderTransformOrigin = RelativePoint.Center, RenderTransform = new ScaleTransform() };
                _cupidPops.Add(heart);
                _seasonOverlay.Children.Add(heart);
            }
            _seasonOverlay.Children.Add(_cupidFlyingArrow);
            _seasonOverlay.Children.Add(_cupid);
        }

        private static Canvas CupidWing(ScaleTransform flap, bool left)
        {
            var wing = new Canvas { Width = 110, Height = 80, RenderTransformOrigin = new RelativePoint(left ? 1 : 0, 0.6, RelativeUnit.Relative), RenderTransform = flap };
            var line = new SolidColorBrush(Color.Parse("#9696AA"));
            var white = new SolidColorBrush(Color.Parse("#FFFFFF"));
            var feathers = new[] { (0.0, 4.0, 110.0, 50.0), (14.0, 26.0, 82.0, 40.0), (28.0, 44.0, 56.0, 30.0) };
            foreach (var brush in new IBrush[] { line, white })
                foreach (var (x, y, w, h) in feathers)
                {
                    double grow = brush == line ? 5 : 0;
                    double left0 = left ? 110 - x - w : x;
                    wing.Children.Add(Place(new Ellipse { Width = w + 2 * grow, Height = h + 2 * grow, Fill = brush }, left0 - grow, y - grow));
                }
            return wing;
        }

        private static Canvas CupidArrow()
        {
            var arrow = new Canvas();
            arrow.Children.Add(new Line { StartPoint = new Point(-44, 0), EndPoint = new Point(112, 0), Stroke = new SolidColorBrush(Color.Parse("#5A3219")), StrokeThickness = 8, StrokeLineCap = PenLineCap.Round });
            arrow.Children.Add(new Polygon { Points = [new Point(-52, -14), new Point(-24, 0), new Point(-52, 14), new Point(-40, 0)], Fill = new SolidColorBrush(Color.Parse("#E6506E")) });
            arrow.Children.Add(Place(new Path
            {
                Data = SmallHeart, Fill = new SolidColorBrush(Color.Parse("#DC1E3C")), RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Relative),
                RenderTransform = new TransformGroup { Children = { new RotateTransform(-90), new ScaleTransform(1.7, 1.7) } }
            }, 108, 17));
            return arrow;
        }

        private void ApplyCupid(bool visible)
        {
            if (_cupid.IsVisible == visible) return;
            _cupid.IsVisible = visible;
            if (visible) return;
            _cupidFlyingArrow.IsVisible = false;
            foreach (var (heart, _) in _cupidTrail) heart.IsVisible = false;
            foreach (var heart in _cupidPops) heart.IsVisible = false;
            _cupidShotAt = -1;
        }

        private void StepCupid(double t)
        {
            if (!_cupid.IsVisible) return;
            double width = _seasonOverlay.Bounds.Width, height = _seasonOverlay.Bounds.Height;
            if (width <= 0 || height <= 0) return;
            double scale = StageScale();
            double dt = Math.Clamp(t - _cupidLast, 0, 0.1);
            _cupidLast = t;
            double left = CupidMargin * scale, right = width - CupidMargin * scale;
            if (double.IsNaN(_cupidX))
            {
                _cupidX = left;
                _cupidNextShot = t + 5;
            }
            double since = _cupidShotAt < 0 ? -1 : t - _cupidShotAt;
            bool paused = since >= 0 && since < CupidPause;
            if (!paused && _cupidShotAt >= 0) _cupidShotAt = -1;
            if (!paused)
            {
                _cupidX += _cupidDir * CupidSpeed * scale * dt;
                if (_cupidX > right) { _cupidX = right; _cupidDir = -1; }
                if (_cupidX < left) { _cupidX = left; _cupidDir = 1; }
                if (t >= _cupidNextShot && _cupidX > width * 0.2 && _cupidX < width * 0.8)
                {
                    _cupidDir = _cupidX < width / 2 ? 1 : -1;
                    _cupidShotAt = t;
                    since = 0;
                    paused = true;
                    _cupidNextShot = t + CupidPause + 8 + Random.Shared.NextDouble() * 6;
                }
            }
            double bob = paused ? 5 * Math.Sin(t * 3) : 9 * Math.Sin(t * 2.4);
            double y = CupidHeight * scale + bob * scale;
            double size = CupidSize * scale;
            _cupidScale.ScaleX = _cupidDir * size;
            _cupidScale.ScaleY = size;
            Canvas.SetLeft(_cupid, _cupidX - MascotWidth / 2);
            Canvas.SetTop(_cupid, y - MascotHeight / 2);

            double flap = Math.Sin(t * (paused ? 12 : 18));
            _cupidWingLeft.ScaleY = _cupidWingRight.ScaleY = 0.75 + 0.25 * flap;
            double pull = !paused ? 0 : since < CupidDraw ? 34 * Ease(since / CupidDraw) : 0;
            _cupidRig.Pose(lean: paused ? 0 : 8, bounce: 0, arms: (-70 - pull * 0.6, -90), legs: (8 + 6 * flap, -8 - 6 * flap));
            _cupidRig.Eyes.ScaleX = 1.05;
            _cupidRig.Eyes.ScaleY = paused && since < CupidDraw ? 0.6 : 1.05;
            _cupidRig.Brows.IsVisible = false;
            _cupidRig.Gaze.X = 6;
            _cupidRig.Gaze.Y = 0;
            _cupidString.Points = [new Point(0, -70), new Point(-pull, 0), new Point(0, 70)];
            Canvas.SetLeft(_cupidHeldArrow, -pull);
            _cupidHeldArrow.IsVisible = !paused || since < CupidDraw || since > CupidPause - 0.5;

            if (paused && since >= CupidDraw && since < CupidDraw + CupidFlight + CupidPop)
            {
                if (!_cupidFlyingArrow.IsVisible && since < CupidDraw + 0.1)
                {
                    _cupidShotDir = _cupidDir;
                    _cupidShotFrom = new Point(_cupidX + _cupidDir * (CupidBow.X - MascotWidth / 2) * size, y + (CupidBow.Y - MascotHeight / 2) * size);
                }
                double flight = Math.Min(1, (since - CupidDraw) / CupidFlight);
                var tip = new Point(_cupidShotFrom.X + _cupidShotDir * CupidShotReach * scale * Ease(flight), _cupidShotFrom.Y + 10 * scale * flight * flight);
                _cupidFlyingArrow.IsVisible = flight < 1;
                _cupidArrowScale.ScaleX = _cupidShotDir * size;
                _cupidArrowScale.ScaleY = size;
                Canvas.SetLeft(_cupidFlyingArrow, tip.X);
                Canvas.SetTop(_cupidFlyingArrow, tip.Y);
                double pop = (since - CupidDraw - CupidFlight) / CupidPop;
                for (int i = 0; i < _cupidPops.Count; i++)
                {
                    var heart = _cupidPops[i];
                    heart.IsVisible = pop >= 0 && pop < 1;
                    if (!heart.IsVisible) continue;
                    double angle = 2 * Math.PI * i / _cupidPops.Count - Math.PI / 2;
                    double reach = 46 * scale * Ease(pop);
                    var end = new Point(tip.X + _cupidShotDir * 112 * size, tip.Y);
                    if (heart.RenderTransform is ScaleTransform grow) grow.ScaleX = grow.ScaleY = scale * (0.8 + 0.4 * (1 - pop));
                    heart.Opacity = 1 - pop;
                    Canvas.SetLeft(heart, end.X + Math.Cos(angle) * reach - 10);
                    Canvas.SetTop(heart, end.Y + Math.Sin(angle) * reach - 9);
                }
            }
            else
            {
                _cupidFlyingArrow.IsVisible = false;
                foreach (var heart in _cupidPops) heart.IsVisible = false;
            }

            if (!paused && t - _cupidTrailLast >= CupidTrailEvery)
            {
                _cupidTrailLast = t;
                _cupidTrailBorn[_cupidTrailNext] = t;
                _cupidTrailAt[_cupidTrailNext] = new Point(_cupidX - _cupidDir * 70 * size * 2.6, y + 20 * size);
                _cupidTrailNext = (_cupidTrailNext + 1) % CupidTrailHearts;
            }
            for (int i = 0; i < _cupidTrail.Count; i++)
            {
                var (heart, grow) = _cupidTrail[i];
                double age = t - _cupidTrailBorn[i];
                bool alive = _cupidTrailBorn[i] > 0 && age < CupidTrailLife;
                heart.IsVisible = alive;
                if (!alive) continue;
                double life = age / CupidTrailLife;
                heart.Opacity = 0.75 * (1 - life);
                grow.ScaleX = grow.ScaleY = scale * (0.6 + 0.5 * life);
                Canvas.SetLeft(heart, _cupidTrailAt[i].X - 10);
                Canvas.SetTop(heart, _cupidTrailAt[i].Y - 9 - 18 * scale * life);
            }
        }
    }
}
