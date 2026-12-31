using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private readonly Border _npPlayerBar = new()
        {
            IsVisible = false, Background = Palette.Card, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8),
            Margin = new Thickness(16, 0, 16, 16), VerticalAlignment = VerticalAlignment.Bottom
        };
        private string? _npBarKey;
        private NowPlayingControls? _npBarControls;
        private VolumeControls? _npBarVolume;

        private bool NpControlsShown => _owner.NowPlayingControlsShown && !_owner.NowPlayingPlayerBar;

        private double NpPlayerBarHeight => _npPlayerBar.IsVisible ? _npPlayerBar.Bounds.Height + _npPlayerBar.Margin.Bottom : 0;

        private Task SetNowPlayingPlayerBar()
        {
            if (!_owner.NowPlayingPlayerBar) _owner.NowPlayingPlayerBar = true;
            ArrangeNowPlayingParts();
            ApplyNowPlayingControls();
            LayoutLyrics();
            return Task.CompletedTask;
        }

        private void ApplyNowPlayingPlayerBar()
        {
            string? ip = _npIp is { Length: > 0 } shown && _owner.NowPlayingPlayerBar ? shown : null;
            string? key = ip == null ? null : $"{ip}|{_owner.IsDeviceLocked(ip)}";
            _npPlayerBar.IsVisible = ip != null;
            if (key == _npBarKey) return;
            _npBarKey = key;
            _npBarControls = null;
            _npBarVolume = null;
            if (ip == null)
            {
                _npPlayerBar.Child = null;
                return;
            }
            _npPlayerBar.Child = BuildLibraryBar(ip, OpenQueueFromBigPlayer, false, out var controls, out var volume);
            _npBarControls = controls;
            _npBarVolume = volume;
            volume.Slider.Width = double.NaN;
            if (volume.Slider.Parent is Control volumeRow) volumeRow.Width = BarButtonsWidth;
            if (_statuses.ContainsKey(ip)) ApplyNowPlayingTo(ip, controls);
            ApplyVolumeTo(ip, volume);
        }

        private void OpenQueueFromBigPlayer()
        {
            if (QueueAllowed)
            {
                ToggleQueuePanel(!QueueShown);
                return;
            }
            if (_queuePage == null) return;
            HideNowPlayingView();
            ShowPage(_queuePage);
            Activate();
        }
    }
}
