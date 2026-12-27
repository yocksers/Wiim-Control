using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private static readonly IBrush CornerClockBrush = new SolidColorBrush(Color.FromArgb(225, 255, 255, 255));
        private static readonly FontFamily CornerClockFont = FontFamily.Default;
        private readonly TextBlock _npCornerClock = new()
        {
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(28, 46, 0, 0),
            FontSize = 26, FontWeight = FontWeight.SemiBold, Foreground = CornerClockBrush, IsHitTestVisible = false, IsVisible = false
        };
        private readonly DispatcherTimer _npCornerClockTimer = new() { Interval = TimeSpan.FromSeconds(1) };

        private Control BuildCornerClock()
        {
            Loc.Keep(_npCornerClock);
            _npCornerClockTimer.Tick += (_, _) => UpdateCornerClock();
            return _npCornerClock;
        }

        private const double ClockSide = 28;
        private const double ClockTop = 46;

        private Task SetClockCorner(OsdCorner corner)
        {
            _owner.NowPlayingClockCorner = corner;
            ApplyCornerClock();
            return Task.CompletedTask;
        }

        private OsdCorner ShownClockCorner =>
            IsGallery(NpStyle) && _owner.NowPlayingClockCorner == OsdCorner.BottomLeft ? OsdCorner.BottomRight : _owner.NowPlayingClockCorner;

        private void PlaceCornerClock()
        {
            var corner = ShownClockCorner;
            bool right = corner is OsdCorner.TopRight or OsdCorner.BottomRight;
            bool bottom = corner is OsdCorner.BottomLeft or OsdCorner.BottomRight;
            _npCornerClock.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            _npCornerClock.VerticalAlignment = bottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
            _npCornerClock.Margin = new Thickness(right ? 0 : ClockSide, bottom ? 0 : ClockTop, right ? ClockSide : 0, bottom ? ClockSide : 0);
        }

        private Task SetCornerClock(bool show)
        {
            _owner.NowPlayingCornerClock = show;
            ApplyCornerClock();
            return Task.CompletedTask;
        }

        private void ApplyCornerClock()
        {
            bool on = _owner.NowPlayingCornerClock && _npOverlay.IsVisible && NpStyle != NowPlayingStyle.Glance;
            var style = NpStyle;
            _npCornerClock.FontFamily = style switch
            {
                NowPlayingStyle.Pixel => PixelFont,
                NowPlayingStyle.Polaroid => PolaroidHand,
                _ => CornerClockFont
            };
            _npCornerClock.FontSize = style == NowPlayingStyle.Pixel ? 20 : 26;
            PlaceCornerClock();
            _npCornerClock.IsVisible = on;
            if (on)
            {
                UpdateCornerClock();
                _npCornerClockTimer.Start();
            }
            else _npCornerClockTimer.Stop();
        }

        private bool ClockFullDay => _owner.NowPlayingClockHours == TwentyFourHourClock || _owner.NowPlayingClockHours == SystemClock && FlipClock.SystemTwentyFourHour;

        private void UpdateCornerClock()
        {
            var now = DateTime.Now;
            string text = ClockFullDay
                ? now.ToString("HH:mm", CultureInfo.InvariantCulture)
                : now.ToString("h:mm", CultureInfo.InvariantCulture) + (now.Hour < 12 ? " AM" : " PM");
            if (_npCornerClock.Text != text) _npCornerClock.Text = text;
        }
    }
}
