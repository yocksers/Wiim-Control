using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace WiimControl;

sealed partial class WiimController
{
    internal static DateTime EasterSunday(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100, d = b / 4, e = b % 4, f = (b + 8) / 25, g = (b - f + 1) / 3;
        int h = (19 * a + b - d - g + 15) % 30, i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7, m = (a + 11 * h + 22 * l) / 451;
        int month = (h + l - 7 * m + 114) / 31, day = (h + l - 7 * m + 114) % 31 + 1;
        return new DateTime(year, month, day);
    }

    internal static bool IsEasterTime(DateTime day)
    {
        var sunday = EasterSunday(day.Year);
        return day.Date >= sunday.AddDays(-3) && day.Date <= sunday.AddDays(1);
    }

    internal static bool IsHalloweenTime(DateTime day) => day is { Month: 10, Day: >= 24 } or { Month: 11, Day: 1 };

    internal static bool IsValentinesDay(DateTime day) => day is { Month: 2, Day: 14 };

    private sealed partial class SettingsWindow
    {
        private bool _mascotHalloween;
        private bool _mascotEaster;
        private bool _mascotValentine;
        private MascotRig? _mascotRig;
        private readonly Canvas _rivalSheet = GhostSheet();

        private void CheckHolidays(DateTime now, bool holidays)
        {
            _mascotHalloween = holidays && IsHalloweenTime(now);
            _mascotEaster = holidays && IsEasterTime(now);
            _mascotValentine = holidays && IsValentinesDay(now);
        }

        private IEnumerable<MascotRig> AllMascotRigs()
        {
            if (_mascotRig != null) yield return _mascotRig;
            yield return _rivalRig;
            yield return _miniRig;
            yield return _straggleRig;
            yield return _cupidRig;
            foreach (var (_, rig, _, _, _) in _stampeders) yield return rig;
            foreach (var (_, rig, _) in _carriers) yield return rig;
        }

        private static void ShowIf(Control? control, bool on)
        {
            if (control != null && control.IsVisible != on) control.IsVisible = on;
        }

        private void ApplyHolidayLooks()
        {
            foreach (var rig in AllMascotRigs())
            {
                bool rival = ReferenceEquals(rig, _rivalRig);
                ShowIf(rig.HeartView, _mascotValentine);
                ShowIf(rig.ConeView, !_mascotValentine);
                ShowIf(rig.PumpkinView, _mascotHalloween && !rival);
                ShowIf(rig.EarsView, _mascotEaster);
            }
            ShowIf(_rivalSheet, _mascotHalloween);
        }

        private static Path HeartMouth(ScaleTransform pulse) => new()
        {
            Data = Geometry.Parse("M46,82 C20,62 0,46 0,24 C0,10 11,0 24,0 C34,0 42,6 46,14 C50,6 58,0 68,0 C81,0 92,10 92,24 C92,46 72,62 46,82 Z"),
            Width = 92, Height = 84, Stretch = Stretch.Fill, IsVisible = false, IsHitTestVisible = false,
            Fill = new RadialGradientBrush
            {
                Center = new RelativePoint(0.35, 0.3, RelativeUnit.Relative), GradientOrigin = new RelativePoint(0.35, 0.3, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#FF8FA3"), 0), new GradientStop(Color.Parse("#E5383B"), 0.55), new GradientStop(Color.Parse("#A4161A"), 1) }
            },
            Stroke = new SolidColorBrush(Color.Parse("#6A040F")), StrokeThickness = 3,
            RenderTransformOrigin = RelativePoint.Center, RenderTransform = pulse
        };

        private static Canvas PumpkinHat()
        {
            var hat = new Canvas { Width = 124, Height = 80, IsVisible = false, IsHitTestVisible = false };
            var orange = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#FFA94D"), 0), new GradientStop(Color.Parse("#F76707"), 0.55), new GradientStop(Color.Parse("#C2410C"), 1) }
            };
            hat.Children.Add(Place(new Rectangle { Width = 12, Height = 20, RadiusX = 4, RadiusY = 4, Fill = new SolidColorBrush(Color.Parse("#3F6212")) }, 56, 0));
            hat.Children.Add(Place(new Ellipse { Width = 124, Height = 70, Fill = orange, Stroke = new SolidColorBrush(Color.Parse("#9A3412")), StrokeThickness = 2 }, 0, 10));
            var rib = new SolidColorBrush(Color.FromArgb(90, 154, 52, 18));
            foreach (double width in new[] { 84.0, 40.0 })
                hat.Children.Add(Place(new Ellipse { Width = width, Height = 68, Stroke = rib, StrokeThickness = 2 }, (124 - width) / 2, 11));
            var glow = new SolidColorBrush(Color.Parse("#FFE066"));
            hat.Children.Add(new Polygon { Points = [new Point(34, 38), new Point(48, 38), new Point(41, 26)], Fill = glow });
            hat.Children.Add(new Polygon { Points = [new Point(76, 38), new Point(90, 38), new Point(83, 26)], Fill = glow });
            hat.Children.Add(new Polygon
            {
                Points = [new Point(30, 50), new Point(94, 50), new Point(86, 62), new Point(76, 56), new Point(68, 64), new Point(56, 64), new Point(48, 56), new Point(38, 62)],
                Fill = glow
            });
            return hat;
        }

        private static Canvas BunnyEars()
        {
            var ears = new Canvas { Width = 96, Height = 104, IsVisible = false, IsHitTestVisible = false };
            var white = new SolidColorBrush(Color.Parse("#F4F4F2"));
            var pink = new SolidColorBrush(Color.Parse("#F9A8D4"));
            foreach (var (left, angle) in new[] { (10.0, -12.0), (56.0, 12.0) })
            {
                var ear = new Canvas
                {
                    Width = 30, Height = 96, RenderTransformOrigin = new RelativePoint(0.5, 1, RelativeUnit.Relative), RenderTransform = new RotateTransform(angle)
                };
                ear.Children.Add(new Ellipse { Width = 30, Height = 96, Fill = white, Stroke = new SolidColorBrush(Color.Parse("#B8BDC4")), StrokeThickness = 1.5 });
                ear.Children.Add(Place(new Ellipse { Width = 14, Height = 66, Fill = pink }, 8, 14));
                ears.Children.Add(Place(ear, left, 6));
            }
            return ears;
        }

        private static Canvas GhostSheet()
        {
            var sheet = new Canvas { Width = MascotWidth, Height = MascotHeight, IsVisible = false, IsHitTestVisible = false };
            sheet.Children.Add(new Path
            {
                Data = Geometry.Parse("M14,214 L14,96 C14,30 52,14 100,14 C148,14 186,30 186,96 L186,214 C176,202 166,202 158,214 C150,226 138,226 130,214 " +
                                      "C122,202 110,202 100,214 C92,226 80,226 72,214 C64,202 52,202 44,214 C36,226 24,226 14,214 Z"),
                Fill = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Color.Parse("#FFFFFF"), 0), new GradientStop(Color.Parse("#E6E8EC"), 0.6), new GradientStop(Color.Parse("#C9CDD3"), 1) }
                },
                Stroke = new SolidColorBrush(Color.Parse("#9AA0A8")), StrokeThickness = 2
            });
            var hole = new SolidColorBrush(Color.Parse("#16171A"));
            foreach (double x in new[] { 67.0, 101.0 })
                sheet.Children.Add(Place(new Ellipse { Width = 32, Height = 38, Fill = hole }, x, 53));
            return sheet;
        }
    }
}
