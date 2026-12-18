using Avalonia.Controls;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private static readonly TimeSpan StateSettle = TimeSpan.FromSeconds(1);
        private WindowState? _appRestoreState;
        private readonly List<(Button Button, PathIcon Icon)> _appFullScreenButtons = [];

        private Button AppFullScreenButton()
        {
            var pill = IconPill(Icons.FullScreen, null);
            pill.Button.Click += (_, _) => SetAppFullScreen(_appRestoreState == null);
            _appFullScreenButtons.Add(pill);
            ApplyAppFullScreenButton();
            if (_appFullScreenButtons.Count == 1) WatchAppFullScreen();
            return pill.Button;
        }

        private void WatchAppFullScreen()
        {
            PropertyChanged += (_, e) =>
            {
                if (e.Property != WindowStateProperty || WindowState == WindowState.FullScreen || _appRestoreState == null) return;
                AfterStateSettles(this, () =>
                {
                    if (_appRestoreState == null) return;
                    _appRestoreState = null;
                    ApplyAppFullScreenButton();
                });
            };
        }

        private void SetAppFullScreen(bool on)
        {
            if (on && _appRestoreState == null)
            {
                _appRestoreState = WindowState;
                WindowState = WindowState.FullScreen;
            }
            else if (!on && _appRestoreState is { } restore)
            {
                _appRestoreState = null;
                WindowState = restore;
            }
            ApplyAppFullScreenButton();
        }

        private static void AfterStateSettles(Window window, Action leftFullScreen) =>
            DispatcherTimer.RunOnce(() =>
            {
                if (window.WindowState != WindowState.FullScreen) leftFullScreen();
            }, StateSettle);

        private void KeepFullScreenAfterBigPlayer()
        {
            if (_npRestoreState is not { } before) return;
            _npRestoreState = null;
            _appRestoreState ??= before != WindowState.FullScreen ? before : _owner._windowMaximized ? WindowState.Maximized : WindowState.Normal;
            if (WindowState != WindowState.FullScreen) WindowState = WindowState.FullScreen;
            ApplyFullScreenButton();
            ApplyAppFullScreenButton();
        }

        private void ApplyAppFullScreenButton()
        {
            bool on = _appRestoreState != null;
            foreach (var (button, icon) in _appFullScreenButtons)
            {
                icon.Data = on ? Icons.FullScreenExit : Icons.FullScreen;
                ToolTip.SetTip(button, on ? "Leave full screen (Esc)" : "Show Wiim Control full screen (F11)");
            }
        }
    }
}
