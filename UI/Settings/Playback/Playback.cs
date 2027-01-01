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
        private readonly Dictionary<string, (int PositionMs, DateTime Fetched, bool Playing)> _positions = new();
        private readonly DispatcherTimer _positionTimer = new() { Interval = TimeSpan.FromSeconds(1) };

        private string TargetOf(string ip) =>
            _multiroom != null && _multiroom.LeaderOf.TryGetValue(ip, out var leader) ? leader : ip;

        private static bool IsNetworkSource(DeviceStatus status) => IsNetworkMode(status.Mode);

        private Grid BuildPositionRow(string ip, out LevelSlider slider, out TextBlock elapsed, out TextBlock total) =>
            BuildPositionRow(_owner, seconds => SeekAsync(ip, seconds), out slider, out elapsed, out total);

        private static Grid BuildPositionRow(WiimController owner, Func<int, Task> seek, out LevelSlider slider, out TextBlock elapsed, out TextBlock total)
        {
            var position = new LevelSlider { Margin = new Thickness(8, 0), VerticalAlignment = VerticalAlignment.Center };
            var elapsedText = new TextBlock { Classes = { "dim", "small" }, MinWidth = 34, VerticalAlignment = VerticalAlignment.Center };
            var totalText = new TextBlock
            {
                Classes = { "dim", "small" }, MinWidth = 34, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center
            };
            foreach (var label in new[] { elapsedText, totalText }) TimeRoom.Reserve(label, () => position.Maximum);
            position.ValueChanged += (_, _) => { if (position.IsDragging) elapsedText.Text = owner.ElapsedText(position.Value, position.Maximum); };
            owner.MakeTimeToggle(elapsedText, () =>
            {
                if (!string.IsNullOrEmpty(elapsedText.Text)) elapsedText.Text = owner.ElapsedText(position.Value, position.Maximum);
            });
            position.ValueCommitted += async (_, _) => await seek(position.Value);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 6, 0, 0), IsVisible = false };
            row.Children.Add(elapsedText);
            Grid.SetColumn(position, 1);
            row.Children.Add(position);
            Grid.SetColumn(totalText, 2);
            row.Children.Add(totalText);
            slider = position;
            elapsed = elapsedText;
            total = totalText;
            return row;
        }

        private async Task SeekAsync(string ip, int seconds)
        {
            if (_positions.TryGetValue(ip, out var p)) _positions[ip] = (seconds * 1000, DateTime.UtcNow, p.Playing);
            string target = TargetOf(ip);
            if (_statuses.TryGetValue(target, out var status))
                _statuses[target] = status with { PositionMs = seconds * 1000, PositionAt = DateTime.UtcNow };
            await _owner.SeekAsync(TargetOf(ip), seconds);
            await Task.Delay(800);
            if (IsVisible) await RefreshDeviceStatusesAsync();
        }

        private async Task ToggleShuffleAsync(string ip)
        {
            if (!_statuses.TryGetValue(TargetOf(ip), out var status)) return;
            var (shuffle, repeat) = ParseLoop(_owner.WithComputerPlayback(TargetOf(ip), status).Loop);
            await ChangeLoopAsync(ip, LoopMode(!shuffle, repeat));
        }

        private async Task CycleRepeatAsync(string ip)
        {
            if (!_statuses.TryGetValue(TargetOf(ip), out var status)) return;
            var (shuffle, repeat) = ParseLoop(_owner.WithComputerPlayback(TargetOf(ip), status).Loop);
            await ChangeLoopAsync(ip, LoopMode(shuffle, repeat switch { 0 => 2, 2 => 1, _ => 0 }));
        }

        private async Task ChangeLoopAsync(string ip, int mode)
        {
            string target = TargetOf(ip);
            if (_statuses.TryGetValue(target, out var status))
            {
                _statuses[target] = status with { Loop = mode };
                ApplyNowPlaying(target);
                ApplyFollowers();
            }
            await _owner.SetLoopModeAsync(target, mode);
            await Task.Delay(600);
            if (IsVisible) await RefreshDeviceStatusesAsync();
        }

        private void ApplyPlayback(string ip, NowPlayingControls c, DeviceStatus status)
        {
            bool network = IsNetworkSource(status);
            var (shuffle, repeat) = ParseLoop(status.Loop);
            bool radio = IsInternetRadio(status);
            c.Shuffle.IsVisible = c.Repeat.IsVisible = network && !radio && status.Transport && _owner.AbilitiesOf(ip).ShuffleRepeat || status.LoopFromComputer;
            c.Previous.IsVisible = c.Next.IsVisible = !radio && status.Transport;
            c.PlayPause.IsVisible = status.Transport;
            SetActive(c.ShuffleIcon, shuffle);
            SetActive(c.RepeatIcon, repeat > 0);
            c.RepeatIcon.Data = repeat == 1 ? Icons.RepeatOnce : Icons.Repeat;
            ToolTip.SetTip(c.Shuffle, shuffle ? "Shuffle is on" : "Shuffle is off");
            ToolTip.SetTip(c.Repeat, repeat switch { 1 => "Repeat one", 2 => "Repeat all", _ => "Repeat is off" });

            bool canSeek = (network || _owner.PlaysFromComputer(TargetOf(ip), status.Mode)) && status.Transport;
            bool seekable = canSeek && status.DurationMs > 0;
            if (seekable) _seekableAt[ip] = (DateTime.UtcNow, status.Mode);
            bool bridging = !seekable && canSeek && _seekableAt.TryGetValue(ip, out var last) && last.Mode == status.Mode &&
                            DateTime.UtcNow - last.At < SeekRowHold;
            ShowPositionRow(c, seekable || bridging);
            if (seekable)
            {
                _positions[ip] = (status.PositionMs, status.PositionAt, status.IsPlaying);
                c.Position.Maximum = Math.Max(1, status.DurationMs / 1000);
                c.Total.Text = FormatTime(status.DurationMs / 1000);
                ShowPosition(c, status.PositionNow);
                return;
            }
            _positions.Remove(ip);
            if (bridging) ShowPosition(c, 0);
        }

        private static readonly TimeSpan SeekRowHold = TimeSpan.FromSeconds(5);
        private readonly Dictionary<string, (DateTime At, int Mode)> _seekableAt = new();

        private static void SetActive(PathIcon icon, bool active)
        {
            if (active) icon.Foreground = Palette.AccentText;
            else icon.ClearValue(PathIcon.ForegroundProperty);
        }

        private void ShowPosition(NowPlayingControls c, int positionMs)
        {
            if (c.Position.IsDragging) return;
            int seconds = Math.Clamp(positionMs / 1000, 0, c.Position.Maximum);
            c.Position.Value = seconds;
            c.Elapsed.Text = _owner.ElapsedText(seconds, c.Position.Maximum);
        }

        private void OnTimeDisplayChanged()
        {
            ShowBarRemaining();
            UpdateNixieProgress();
            UpdatePixelProgress();
        }

        private void AdvancePositions()
        {
            AdvanceLocalPlayer();
            foreach (var (ip, p) in _positions)
            {
                if (!p.Playing) continue;
                int positionMs = p.PositionMs + (int)(DateTime.UtcNow - p.Fetched).TotalMilliseconds;
                if (_nowPlayingControls.TryGetValue(ip, out var c)) ShowPosition(c, positionMs);
                if (_npIp == ip && _npControls != null) ShowPosition(_npControls, positionMs);
                if (_npIp == ip && _npBarControls != null) ShowPosition(_npBarControls, positionMs);
                AdvanceLibraryPlayer(ip, positionMs);
                if (_barIp == ip && _barControls != null)
                {
                    ShowPosition(_barControls, positionMs);
                    ShowBarRemaining();
                }
            }
        }
    }
}
