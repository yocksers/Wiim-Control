using Avalonia.Media.Imaging;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private TaskbarPlayer? _taskbarPlayer;
        private Bitmap? _taskbarCover;
        private string _taskbarCoverUrl = string.Empty;

        private void SetUpTaskbar()
        {
            if (!OperatingSystem.IsWindows()) return;
            _taskbarPlayer = new TaskbarPlayer(this, command => _owner.HandleCommand(command), TaskbarStateNow);
            Closed += (_, _) => _taskbarPlayer?.Dispose();
        }

        private TaskbarState TaskbarStateNow()
        {
            string ip = _owner._deviceIp;
            if (!_owner.TaskbarPlayer || string.IsNullOrEmpty(ip) || !_statuses.TryGetValue(ip, out var status))
                return new TaskbarState(false, false, false, string.Empty, null);
            var (title, artist, _) = _owner.NowPlayingTexts(status, TargetOf(ip), TargetOf(ip) != ip);
            string tip = string.Join(" – ", new[] { title, artist }.Where(t => t.Length > 0));
            bool ready = status.ArtUrl.Length > 0 && status.ArtUrl == _taskbarCoverUrl;
            return new TaskbarState(true, status.IsPlaying, status.Transport && !_owner.IsDeviceLocked(ip), tip, ready ? _taskbarCover : null);
        }

        internal void UpdateTaskbar()
        {
            if (_taskbarPlayer == null) return;
            string url = _owner.TaskbarPlayer && _statuses.TryGetValue(_owner._deviceIp, out var status) ? status.ArtUrl : string.Empty;
            if (url != _taskbarCoverUrl)
            {
                _taskbarCoverUrl = url;
                _taskbarCover = null;
                if (url.Length > 0) _ = LoadTaskbarCoverAsync(url);
            }
            _taskbarPlayer.Update();
        }

        private async Task LoadTaskbarCoverAsync(string url)
        {
            var cover = await _owner.GetArtworkAsync(url);
            if (url != _taskbarCoverUrl) return;
            _taskbarCover = cover;
            _taskbarPlayer?.Update();
        }
    }
}
