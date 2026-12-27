using System.Globalization;
using System.Text;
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
        private const double DecorFloor = StageCover + 8;
        private const double WebSize = 300;
        private const double CandleCentre = 150;
        private const double WebLeftSize = 0.9;
        private const double LanternTall = 1.3;
        private const double WebRightSize = 0.78;
        private const double CoverSpiderAcross = 730;
        private static readonly (double FromEdge, bool Right, double Radius)[] LanternSpots = [(70, false, 46), (128, false, 30), (78, true, 52)];

        private readonly Canvas _seasonOverlay = new() { IsHitTestVisible = false, ClipToBounds = true };
        private readonly Canvas _seasonUnder = new() { IsHitTestVisible = false, ClipToBounds = true };
        private readonly Canvas _halloweenUnder = new() { IsVisible = false, IsHitTestVisible = false };
        private readonly List<(Canvas Lantern, ScaleTransform Scale, double FromEdge, bool Right)> _lanterns = [];
        private readonly Canvas _halloweenFloor = new() { IsVisible = false, IsHitTestVisible = false };
        private readonly Canvas _halloweenFront = new() { IsVisible = false, IsHitTestVisible = false, ZIndex = 2 };
        private readonly Canvas _halloweenSky = new() { IsVisible = false, IsHitTestVisible = false };
        private readonly Canvas _webLeft = Cobweb();
        private readonly Canvas _webRight = Cobweb();
        private readonly ScaleTransform _webLeftScale = new();
        private readonly ScaleTransform _webRightScale = new();
        private readonly List<(Control Glow, double Speed, double Phase)> _decorGlows = [];
        private readonly List<(ScaleTransform Flame, double Speed, double Phase)> _decorFlames = [];
        private readonly List<(Canvas Spider, Line Thread, ScaleTransform Scale, double Across, double Hang, double Speed, double Phase)> _skySpiders = [];
        private (Canvas Spider, Line Thread)? _coverSpider;

        private void BuildHalloweenDecor()
        {
            _npStage.Children.Insert(0, _halloweenFloor);
            foreach (var (fromEdge, right, radius) in LanternSpots)
            {
                var lantern = Lantern(radius);
                var scale = new ScaleTransform();
                lantern.RenderTransformOrigin = new RelativePoint(0.5, 1, RelativeUnit.Relative);
                lantern.RenderTransform = scale;
                _halloweenUnder.Children.Add(lantern);
                _lanterns.Add((lantern, scale, fromEdge, right));
            }
            _seasonUnder.Children.Add(_halloweenUnder);
            var candles = Candles();
            _halloweenFloor.Children.Add(Place(candles, CandleCentre - candles.Width / 2, DecorFloor - candles.Height + 4));

            var coverSpider = Spider();
            var coverThread = SpiderThread();
            _halloweenFront.Children.Add(coverThread);
            _halloweenFront.Children.Add(coverSpider);
            coverSpider.RenderTransform = new ScaleTransform(0.7, 0.7);
            coverSpider.RenderTransformOrigin = new RelativePoint(0.5, 0, RelativeUnit.Relative);
            _coverSpider = (coverSpider, coverThread);
            _npStage.Children.Add(_halloweenFront);

            _webLeft.RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Relative);
            _webLeft.RenderTransform = _webLeftScale;
            _webRight.RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Relative);
            _webRight.RenderTransform = _webRightScale;
            _halloweenSky.Children.Add(_webLeft);
            _halloweenSky.Children.Add(_webRight);
            foreach (var (across, hang, speed, phase, size) in new[] { (0.21, 0.27, 0.55, 0.0, 1.1), (0.81, 0.40, 0.42, 2.1, 0.9) })
            {
                var spider = Spider();
                var thread = SpiderThread();
                var scale = new ScaleTransform();
                spider.RenderTransformOrigin = new RelativePoint(0.5, 0, RelativeUnit.Relative);
                spider.RenderTransform = scale;
                _halloweenSky.Children.Add(thread);
                _halloweenSky.Children.Add(spider);
                _skySpiders.Add((spider, thread, scale, across, hang, speed * size, phase));
            }
            _seasonOverlay.Children.Add(_halloweenSky);
        }

        private Canvas Lantern(double radius)
        {
            double scale = radius * 2 / 124;
            double width = radius * 4, height = radius * 2.6;
            var lantern = new Canvas { Width = width, Height = height };
            var glow = new Ellipse
            {
                Width = width, Height = height * 0.9,
                Fill = new RadialGradientBrush
                {
                    GradientStops = { new GradientStop(Color.FromArgb(120, 255, 150, 40), 0), new GradientStop(Color.FromArgb(0, 255, 120, 20), 1) }
                }
            };
            lantern.Children.Add(Place(glow, 0, height * 0.1));
            _decorGlows.Add((glow, 5 + radius % 3, radius));
            var pumpkin = PumpkinHat();
            pumpkin.IsVisible = true;
            pumpkin.RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Relative);
            pumpkin.RenderTransform = new ScaleTransform(scale, scale * LanternTall);
            lantern.Children.Add(Place(pumpkin, width / 2 - 62 * scale, height - 80 * scale * LanternTall));
            return lantern;
        }

        private Canvas Candles()
        {
            var outline = new SolidColorBrush(Color.Parse("#76685C"));
            var body = new SolidColorBrush(Color.Parse("#E8DECC"));
            var drip = new SolidColorBrush(Color.Parse("#F4ECDC"));
            var top = new SolidColorBrush(Color.Parse("#E2D6C2"));
            var shine = new SolidColorBrush(Color.Parse("#FFFBF2"));
            const double width = 110, height = 112, floor = 104, centre = width / 2, line = 2.6;
            var candles = new Canvas { Width = width, Height = height };
            void Blob(double x0, double y0, double x1, double y1, IBrush brush, double grow = 0) =>
                candles.Children.Add(Place(new Ellipse { Width = x1 - x0 + 2 * grow, Height = y1 - y0 + 2 * grow, Fill = brush }, x0 - grow, y0 - grow));
            void Bar(double x0, double y0, double x1, double y1, IBrush brush, double grow = 0) =>
                candles.Children.Add(Place(new Rectangle { Width = x1 - x0 + 2 * grow, Height = y1 - y0 + 2 * grow, RadiusX = 3, RadiusY = 3, Fill = brush }, x0 - grow, y0 - grow));

            var puddle = new[] { (centre - 46, floor - 6, centre + 2, floor + 8), (centre - 12, floor - 7, centre + 44, floor + 7), (centre - 30, floor - 3, centre + 20, floor + 10) };
            foreach (var (x0, y0, x1, y1) in puddle) Blob(x0, y0, x1, y1, outline, line);
            foreach (var (x0, y0, x1, y1) in puddle) Blob(x0, y0, x1, y1, drip);

            var set = new (double Dx, double Dy, double R, double H, (double Across, double Length)[] Drips)[]
            {
                (-16, -4, 12, 70, [(-0.45, 0.5), (0.4, 0.32)]), (14, 0, 11, 52, [(-0.25, 0.46), (0.5, 0.3)]), (-2, 8, 11, 38, [(0.35, 0.42)])
            };
            foreach (var (dx, dy, r, h, drips) in set)
            {
                double x = centre + dx, bottom = floor + dy - 6, ceiling = bottom - h;
                Bar(x - r, ceiling, x + r, bottom, outline, line);
                Blob(x - r, bottom - r * 0.35, x + r, bottom + r * 0.35, outline, line);
                Bar(x - r, ceiling, x + r, bottom, body);
                Blob(x - r, bottom - r * 0.35, x + r, bottom + r * 0.35, body);
                Bar(x - r + 2.5, ceiling + 3, x - r + 5.5, bottom - 3, shine);
                foreach (var (across, length) in drips)
                {
                    double px = x + across * r, end = ceiling + h * length, w = 4.6;
                    Bar(px - w, ceiling - 2, px + w, end, outline, line * 0.8);
                    Blob(px - w - 1.2, end - w, px + w + 1.2, end + w + 2, outline, line * 0.8);
                    Bar(px - w, ceiling - 2, px + w, end, drip);
                    Blob(px - w - 1.2, end - w, px + w + 1.2, end + w + 2, drip);
                }
                Blob(x - r, ceiling - r * 0.32, x + r, ceiling + r * 0.32, outline, line);
                Blob(x - r, ceiling - r * 0.32, x + r, ceiling + r * 0.32, top);
                candles.Children.Add(new Line
                {
                    StartPoint = new Point(x, ceiling - 1), EndPoint = new Point(x, ceiling - 6), Stroke = new SolidColorBrush(Color.Parse("#32281F")), StrokeThickness = 2
                });
                var glow = new Ellipse
                {
                    Width = 44, Height = 44,
                    Fill = new RadialGradientBrush { GradientStops = { new GradientStop(Color.FromArgb(110, 255, 180, 80), 0), new GradientStop(Color.FromArgb(0, 255, 170, 60), 1) } }
                };
                candles.Children.Add(Place(glow, x - 22, ceiling - 36));
                _decorGlows.Add((glow, 7 + dx % 3, dy + dx));
                var flame = new Canvas { Width = 12, Height = 22, RenderTransformOrigin = new RelativePoint(0.5, 1, RelativeUnit.Relative) };
                var flicker = new ScaleTransform();
                flame.RenderTransform = flicker;
                flame.Children.Add(new Path { Data = Flame(6, 22, 5), Fill = new SolidColorBrush(Color.Parse("#FF9628")) });
                flame.Children.Add(Place(new Path { Data = Flame(3, 12, 2.6), Fill = new SolidColorBrush(Color.Parse("#FFE478")) }, 3, 9));
                candles.Children.Add(Place(flame, x - 6, ceiling - 27));
                _decorFlames.Add((flicker, 9 + dy % 4, dx));
            }
            return candles;
        }

        private static Geometry Flame(double half, double height, double round) =>
            Geometry.Parse(string.Create(CultureInfo.InvariantCulture,
                $"M{half},0 C{half + half * 0.5},{height * 0.4} {half * 2},{height * 0.6} {half * 2},{height - round} A{half},{round} 0 0 1 0,{height - round} C0,{height * 0.6} {half * 0.5},{height * 0.4} {half},0 Z"));

        private static Canvas Spider()
        {
            var spider = new Canvas { Width = 64, Height = 56 };
            var dark = new SolidColorBrush(Color.Parse("#141418"));
            foreach (int side in new[] { -1, 1 })
                foreach (var (angle, length, row) in new[] { (-35.0, 30.0, 0), (-10.0, 34.0, 1), (15.0, 34.0, 2), (40.0, 30.0, 3) })
                {
                    double a = angle * Math.PI / 180, kx = 32 + side * 8, ky = 20 + row * 5;
                    var knee = new Point(kx + side * length * 0.55 * Math.Cos(a), ky - 14 + length * 0.35 * Math.Sin(a));
                    var foot = new Point(knee.X + side * length * 0.5, knee.Y + 16);
                    spider.Children.Add(new Polyline { Points = [new Point(kx, ky), knee, foot], Stroke = dark, StrokeThickness = 3, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round });
                }
            spider.Children.Add(Place(new Ellipse { Width = 22, Height = 26, Fill = dark }, 21, 17));
            spider.Children.Add(Place(new Ellipse { Width = 13, Height = 13, Fill = dark }, 25.5, 6));
            var eye = new SolidColorBrush(Color.Parse("#E62828"));
            spider.Children.Add(Place(new Ellipse { Width = 4, Height = 4, Fill = eye }, 27, 9));
            spider.Children.Add(Place(new Ellipse { Width = 4, Height = 4, Fill = eye }, 33, 9));
            return spider;
        }

        private static Line SpiderThread() => new() { Stroke = new SolidColorBrush(Color.FromArgb(170, 235, 235, 240)), StrokeThickness = 1.2 };

        private static Canvas Cobweb()
        {
            const int spokes = 7, rings = 6;
            var angles = Enumerable.Range(0, spokes).Select(i => Math.PI / 2 * i / (spokes - 1)).ToArray();
            var path = new StringBuilder();
            foreach (double a in angles) path.Append(CultureInfo.InvariantCulture, $"M0,0 L{WebSize * Math.Cos(a):0.#},{WebSize * Math.Sin(a):0.#} ");
            for (int k = 1; k <= rings; k++)
            {
                double r = WebSize * k / rings;
                path.Append(CultureInfo.InvariantCulture, $"M{r * Math.Cos(angles[0]):0.#},{r * Math.Sin(angles[0]):0.#} ");
                for (int i = 0; i < spokes - 1; i++)
                {
                    double mid = (angles[i] + angles[i + 1]) / 2, sag = r * 0.88;
                    path.Append(CultureInfo.InvariantCulture,
                        $"Q{sag * Math.Cos(mid):0.#},{sag * Math.Sin(mid):0.#} {r * Math.Cos(angles[i + 1]):0.#},{r * Math.Sin(angles[i + 1]):0.#} ");
                }
            }
            var web = new Canvas { Width = WebSize, Height = WebSize };
            web.Children.Add(new Path { Data = Geometry.Parse(path.ToString()), Stroke = new SolidColorBrush(Color.FromArgb(140, 230, 230, 240)), StrokeThickness = 1.4 });
            return web;
        }

        private void ApplyHalloweenDecor(bool visible)
        {
            if (_halloweenFloor.IsVisible != visible) _halloweenFloor.IsVisible = visible;
            if (_halloweenFront.IsVisible != visible) _halloweenFront.IsVisible = visible;
            if (_halloweenSky.IsVisible != visible) _halloweenSky.IsVisible = visible;
            if (_halloweenUnder.IsVisible != visible) _halloweenUnder.IsVisible = visible;
        }

        private void StepHalloweenDecor(double t)
        {
            if (!_halloweenFloor.IsVisible) return;
            foreach (var (glow, speed, phase) in _decorGlows)
                glow.Opacity = 0.7 + 0.18 * Math.Sin(t * speed + phase) + 0.12 * Math.Sin(t * speed * 2.7 + phase * 1.3);
            foreach (var (flame, speed, phase) in _decorFlames)
            {
                flame.ScaleY = 1 + 0.09 * Math.Sin(t * speed + phase) + 0.05 * Math.Sin(t * speed * 2.3 + phase);
                flame.ScaleX = 1 - 0.05 * Math.Sin(t * speed * 1.4 + phase);
            }
            if (_coverSpider is { } cover)
            {
                double hang = 80 + 22 * Math.Sin(t * 0.5 + 1) + 40 * Math.Pow(Math.Max(0, Math.Sin(t * 0.19 + 4)), 6);
                cover.Thread.StartPoint = new Point(CoverSpiderAcross, 0);
                cover.Thread.EndPoint = new Point(CoverSpiderAcross, hang + 4);
                Canvas.SetLeft(cover.Spider, CoverSpiderAcross - cover.Spider.Width / 2);
                Canvas.SetTop(cover.Spider, hang);
            }
            double width = _seasonOverlay.Bounds.Width, height = _seasonOverlay.Bounds.Height;
            if (width <= 0 || height <= 0) return;
            double scale = StageScale();
            _webLeftScale.ScaleX = _webLeftScale.ScaleY = scale * WebLeftSize;
            _webRightScale.ScaleX = -scale * WebRightSize;
            _webRightScale.ScaleY = scale * WebRightSize;
            if (_npStage.TranslatePoint(new Point(0, DecorFloor), _seasonUnder) is { } floor)
                foreach (var (lantern, size, fromEdge, right) in _lanterns)
                {
                    size.ScaleX = size.ScaleY = scale;
                    double x = right ? width - fromEdge * scale : fromEdge * scale;
                    Canvas.SetLeft(lantern, x - lantern.Width / 2);
                    Canvas.SetTop(lantern, floor.Y - lantern.Height);
                }
            Canvas.SetLeft(_webLeft, 0);
            Canvas.SetLeft(_webRight, width);
            foreach (var (spider, thread, size, across, hang, speed, phase) in _skySpiders)
            {
                double x = width * across;
                double y = height * hang * (1 + 0.12 * Math.Sin(t * speed + phase)) + height * 0.08 * Math.Pow(Math.Max(0, Math.Sin(t * speed * 0.37 + phase * 2)), 6);
                size.ScaleX = size.ScaleY = scale;
                thread.StartPoint = new Point(x, 0);
                thread.EndPoint = new Point(x, y + 4 * scale);
                Canvas.SetLeft(spider, x - spider.Width / 2);
                Canvas.SetTop(spider, y);
            }
        }
    }
}
