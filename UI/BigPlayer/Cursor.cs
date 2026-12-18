using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private static readonly TimeSpan CursorIdle = TimeSpan.FromSeconds(3);
        private readonly DispatcherTimer _npCursorTimer = new() { Interval = CursorIdle };
        private readonly Border _npCursorShield = new()
        {
            Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.None), IsVisible = false
        };

        private Control BuildCursorShield()
        {
            Grid.SetRowSpan(_npCursorShield, 2);
            _npCursorTimer.Tick += (_, _) => HideNowPlayingCursor();
            return _npCursorShield;
        }

        private bool NowPlayingFullScreen => _npOverlay.IsVisible && NowPlayingHost.WindowState == WindowState.FullScreen;

        private void UpdateScreenAwake() => ScreenAwake.Keep(NowPlayingFullScreen && NowPlayingHost.IsVisible);

        private void OnNowPlayingCursor(PointerEventArgs e)
        {
            ShowNowPlayingCursor();
            if (e.Pointer.Type == PointerType.Mouse && NowPlayingFullScreen) _npCursorTimer.Start();
        }

        private void ShowNowPlayingCursor()
        {
            _npCursorTimer.Stop();
            if (_npCursorShield.IsVisible) _npCursorShield.IsVisible = false;
        }

        private void HideNowPlayingCursor()
        {
            _npCursorTimer.Stop();
            if (!NowPlayingFullScreen || _npBrightnessFlyout.IsOpen || _npLyricsDelayFlyout.IsOpen || _npVuSensitivityFlyout.IsOpen) return;
            _npCursorShield.IsVisible = true;
        }
    }
}
