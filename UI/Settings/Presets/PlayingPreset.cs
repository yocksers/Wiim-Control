using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private readonly Dictionary<string, (string Key, QueueNow? Now)> _queueNow = [];
        private readonly HashSet<string> _queueNowLoading = [];

        private sealed record PresetMark(int Number, Border Tile, Border Badge, PlayingIndicator Bars, PathIcon Paused, TextBlock Name, IBrush? NameBrush);

        private void RefreshPlayingPreset(string ip)
        {
            string target = TargetOf(ip);
            bool wanted = _dashboardIp == ip || _presets.ShowsDevice(ip);
            var status = _statuses.GetValueOrDefault(target) ?? _statuses.GetValueOrDefault(ip);
            if (status == null || !QueuePlaysFromDevice(status.Mode) || !IsActivePlayState(status.PlayState))
            {
                _queueNow.Remove(target);
                ApplyPlayingPreset(ip);
                return;
            }
            string key = $"{status.Mode}|{status.Title}|{status.ArtUrl}";
            if (_queueNow.TryGetValue(target, out var known) && known.Key == key || !wanted || !_queueNowLoading.Add(target))
            {
                ApplyPlayingPreset(ip);
                return;
            }
            _ = LoadQueueNowAsync(ip, target, key);
        }

        private static bool IsActivePlayState(string state) =>
            state.Equals("play", StringComparison.OrdinalIgnoreCase) || state.Equals("pause", StringComparison.OrdinalIgnoreCase) ||
            state.Equals("load", StringComparison.OrdinalIgnoreCase);

        private async Task LoadQueueNowAsync(string ip, string target, string key)
        {
            try
            {
                var now = await _owner.GetQueueNowAsync(target);
                _queueNow[target] = (key, now);
            }
            finally { _queueNowLoading.Remove(target); }
            ApplyPlayingPreset(ip);
        }

        private (int? Number, bool Playing) PlayingPresetOf(string ip, IEnumerable<PresetInfo> presets)
        {
            string target = TargetOf(ip);
            if (!_queueNow.TryGetValue(target, out var known)) return (null, false);
            var status = _statuses.GetValueOrDefault(target) ?? _statuses.GetValueOrDefault(ip);
            return (PlayingPreset(presets, known.Now), status?.IsPlaying == true);
        }

        private void ApplyPlayingPreset(string ip)
        {
            if (_dashboardIp == ip && _dashboardPresetList is { } list)
            {
                var (number, playing) = PlayingPresetOf(ip, list.Presets);
                ShowPresetMarks(_dashboardPresetMarks, number, playing);
            }
            _presets.ApplyPlayingPreset(ip);
        }

        private static PresetMark PresetMarkFor(int number, Border tile, TextBlock name, IBrush? nameBrush, HorizontalAlignment side)
        {
            var bars = new PlayingIndicator { Foreground = Brushes.White, IsVisible = false };
            var paused = new PathIcon { Data = Icons.Pause, Width = 12, Height = 12, Foreground = Brushes.White, IsVisible = false };
            var badge = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Margin = new Thickness(6), Background = Palette.Accent,
                HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Top, IsVisible = false,
                Child = new Panel
                {
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Children = { bars, paused }
                }
            };
            return new PresetMark(number, tile, badge, bars, paused, name, nameBrush);
        }

        private static void ShowPresetMarks(IEnumerable<PresetMark> marks, int? number, bool playing)
        {
            foreach (var mark in marks)
            {
                bool current = mark.Number == number;
                mark.Badge.IsVisible = current;
                mark.Bars.IsVisible = current && playing;
                mark.Paused.IsVisible = current && !playing;
                mark.Tile.BorderBrush = current ? Palette.Accent : Brushes.Transparent;
                if (current) mark.Name.Foreground = Palette.AccentText;
                else if (mark.NameBrush != null) mark.Name.Foreground = mark.NameBrush;
                else mark.Name.ClearValue(TextBlock.ForegroundProperty);
                ToolTip.SetTip(mark.Badge, current ? playing ? "Playing now" : "Paused" : null);
            }
        }
    }
}
