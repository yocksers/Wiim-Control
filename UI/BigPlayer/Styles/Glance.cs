using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double GlanceStripScale = 0.8;
        private readonly Grid _npGlance = new() { IsVisible = false };
        private readonly TextBlock _npGlanceTime = Loc.Keep(new TextBlock { FontSize = 290, FontWeight = FontWeight.Light, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, -30) });
        private readonly TextBlock _npGlanceHalf = Loc.Keep(new TextBlock { FontSize = 72, Foreground = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 0, 26), IsVisible = false });
        private readonly TextBlock _npGlanceDate = Loc.Keep(new TextBlock { FontSize = 40, Foreground = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)), Margin = new Thickness(10, 0, 0, 0) });
        private readonly Border _npGlanceControls = new() { Width = 520, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        private readonly Border _npGlanceGlass = new()
        {
            Padding = new Thickness(22, 18, 26, 18), CornerRadius = new CornerRadius(26), Background = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(52, 255, 255, 255)), BorderThickness = new Thickness(1)
        };
        private readonly StackPanel _npGlanceNext = new() { MaxWidth = 280, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(36, 0, 14, 0), IsVisible = false };
        private readonly TextBlock _npGlanceNextTitle = Loc.Keep(new TextBlock { FontSize = 24, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis });
        private readonly TextBlock _npGlanceNextArtist = Loc.Keep(new TextBlock { FontSize = 18, Foreground = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis });
        private readonly DispatcherTimer _npGlanceTimer = new() { Interval = TimeSpan.FromSeconds(1) };

        private static bool IsGlance(NowPlayingStyle style) => style == NowPlayingStyle.Glance;

        private void BuildGlance()
        {
            var art = new Rectangle { Fill = Palette.Input };
            var old = new Rectangle { Opacity = 0, IsHitTestVisible = false };
            _npArtShapes.Add((art, old));
            var picture = new Border
            {
                Width = 170, Height = 170, CornerRadius = new CornerRadius(16), ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center,
                BoxShadow = BoxShadows.Parse("0 10 30 0 #70000000"), Child = new Panel { Children = { art, old } }
            };
            _npGlanceNext.Children.Add(new TextBlock { Text = "Next", FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255)) });
            _npGlanceNext.Children.Add(_npGlanceNextTitle);
            _npGlanceNext.Children.Add(_npGlanceNextArtist);
            var strip = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto") };
            strip.Children.Add(picture);
            _npGlanceControls.Margin = new Thickness(28, 0, 0, 0);
            Grid.SetColumn(_npGlanceControls, 1);
            strip.Children.Add(_npGlanceControls);
            Grid.SetColumn(_npGlanceNext, 2);
            strip.Children.Add(_npGlanceNext);
            _npGlanceGlass.Child = strip;
            var section = new LayoutTransformControl
            {
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(110, 0, 110, 60),
                LayoutTransform = new ScaleTransform(GlanceStripScale, GlanceStripScale), Child = _npGlanceGlass
            };
            var clock = new StackPanel { Margin = new Thickness(110, 40, 0, 0), Children = { new StackPanel { Orientation = Orientation.Horizontal, Children = { _npGlanceTime, _npGlanceHalf } }, _npGlanceDate } };
            _npGlance.Children.Add(new Viewbox
            {
                Stretch = Stretch.Uniform,
                Child = new Panel { Width = DesignWidth, Height = DesignHeight, Children = { clock, section } }
            });
            _npGlanceTimer.Tick += (_, _) => ShowGlanceClock();
        }

        private void ShowGlanceClock()
        {
            var now = DateTime.Now;
            var culture = Loc.Current is { Length: > 0 } code && code != "en" ? CultureInfo.GetCultureInfo(code) : CultureInfo.CurrentCulture;
            _npGlanceTime.Text = now.ToString(ClockFullDay ? "HH':'mm" : "h':'mm", CultureInfo.InvariantCulture).Replace(":", culture.DateTimeFormat.TimeSeparator);
            _npGlanceHalf.IsVisible = !ClockFullDay;
            _npGlanceHalf.Text = now.Hour < 12 ? "AM" : "PM";
            string date = now.ToString(culture.DateTimeFormat.MonthDayPattern, culture);
            string day = culture.DateTimeFormat.GetDayName(now.DayOfWeek);
            _npGlanceDate.Text = $"{char.ToUpper(day[0], culture)}{day[1..]} {date}";
        }

        private void ApplyGlance(bool on)
        {
            if (on)
            {
                ShowGlanceClock();
                _npGlanceTimer.Start();
            }
            else _npGlanceTimer.Stop();
        }

        private void ShowGlanceNext(QueueEntry? entry)
        {
            _npGlanceNext.IsVisible = entry != null;
            if (entry == null) return;
            _npGlanceNextTitle.Text = entry.Title;
            _npGlanceNextArtist.Text = entry.Artist;
        }
    }
}
