using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private static readonly TimeSpan SeenCheck = TimeSpan.FromSeconds(1);

        private readonly HashSet<Window> _npWatchedHosts = [];
        private readonly PictureRenewal _npPictureRenewal = new();
        private DispatcherTimer? _npSeenTimer;
        private bool _npSeen = true;

        private bool NpShowing =>
            _npOverlay.IsVisible && TopLevel.GetTopLevel(_npOverlay) is Window { IsVisible: true } host && host.WindowState != WindowState.Minimized;

        private Control BuildRenderProbe() => new RenderProbe { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

        private void WatchNowPlayingHost()
        {
            _npOverlay.AttachedToVisualTree += (_, _) =>
            {
                if (TopLevel.GetTopLevel(_npOverlay) is Window host && _npWatchedHosts.Add(host))
                {
                    host.PropertyChanged += (_, e) =>
                    {
                        if (e.Property == WindowStateProperty || e.Property == IsVisibleProperty) UpdateStageMotion();
                    };
                    host.Closed += (_, _) => _npWatchedHosts.Remove(host);
                    if (OperatingSystem.IsMacOS()) host.Activated += (_, _) => RenewShownPictures();
                }
            };
            if (!OperatingSystem.IsMacOS()) return;
            _npSeenTimer = new DispatcherTimer(SeenCheck, DispatcherPriority.Background, (_, _) => CheckPicturesSeen());
            _npSeenTimer.Start();
            Closed += (_, _) => _npSeenTimer.Stop();
        }

        private void CheckPicturesSeen()
        {
            bool before = _npSeen;
            _npSeen = NpShowing && TopLevel.GetTopLevel(_npOverlay) is Window host && MacWindows.IsSeen(host);
            if (_npSeen && !before) RenewShownPictures();
        }

        private void RenewShownPictures()
        {
            if (NpShowing) _npPictureRenewal.Renew();
        }

        internal void OnRenderInfoChanged() => Dispatcher.UIThread.Post(() =>
        {
            UpdateStageMotion();
            if (_npSettings.IsVisible) QueueSettingsRefresh();
        });
    }
}
