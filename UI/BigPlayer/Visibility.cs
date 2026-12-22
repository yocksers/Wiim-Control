using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private readonly HashSet<Window> _npWatchedHosts = [];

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
                }
            };
        }

        internal void OnRenderInfoChanged() => Dispatcher.UIThread.Post(() =>
        {
            UpdateStageMotion();
            if (_npSettings.IsVisible) QueueSettingsRefresh();
        });
    }
}
