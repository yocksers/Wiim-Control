using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Rendering;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const RendererDebugOverlays PerformanceOverlays =
            RendererDebugOverlays.Fps | RendererDebugOverlays.RenderTimeGraph | RendererDebugOverlays.DirtyRects;

        private readonly HashSet<Window> _npWatchedHosts = [];
        private bool _npPerformanceOverlay;
        private TopLevel? _npOverlayDiagnosticsHost;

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
                ApplyPerformanceOverlay();
            };
            _npOverlay.DetachedFromVisualTree += (_, _) => ApplyPerformanceOverlay();
            _npOverlay.PropertyChanged += (_, e) =>
            {
                if (e.Property == IsVisibleProperty) ApplyPerformanceOverlay();
            };
        }

        internal void OnRenderInfoChanged() => Dispatcher.UIThread.Post(() =>
        {
            UpdateStageMotion();
            if (_npSettings.IsVisible) QueueSettingsRefresh();
        });

        private Task SetPerformanceOverlay(bool on)
        {
            _npPerformanceOverlay = on;
            ApplyPerformanceOverlay();
            return Task.CompletedTask;
        }

        private void ApplyPerformanceOverlay()
        {
            var host = _npOverlay.IsVisible ? TopLevel.GetTopLevel(_npOverlay) : null;
            if (_npOverlayDiagnosticsHost != null && _npOverlayDiagnosticsHost != host)
                _npOverlayDiagnosticsHost.RendererDiagnostics.DebugOverlays = RendererDebugOverlays.None;
            _npOverlayDiagnosticsHost = host;
            if (host != null) host.RendererDiagnostics.DebugOverlays = _npPerformanceOverlay ? PerformanceOverlays : RendererDebugOverlays.None;
        }
    }
}
