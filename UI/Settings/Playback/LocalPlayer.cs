using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const string LocalPlayerKey = "this computer";

        private sealed record LocalPlayerControls(TextBlock Title, TextBlock Artist, PathIcon PlayPauseIcon, Button Shuffle, PathIcon ShuffleIcon,
            Button Repeat, PathIcon RepeatIcon, Button Previous, Button PlayPause, Button Next, Grid PositionRow, LevelSlider Position,
            TextBlock Elapsed, TextBlock Total, VolumeControls Volume, ArtworkView Art);

        private LocalPlayerControls? _localControls;
        private bool _localHooked;
        private bool _localVolumeUpdating;

        private void HookLocalPlayer()
        {
            if (_localHooked || !LocalPlayerSupported) return;
            _localHooked = true;
            _owner.LocalPlayerChanged += OnLocalPlayerChanged;
            Closed += (_, _) => _owner.LocalPlayerChanged -= OnLocalPlayerChanged;
            PushLocalStatus();
        }

        private void OnLocalPlayerChanged()
        {
            ApplyLocalPlayer();
            PushLocalStatus();
        }

        private void PushLocalStatus()
        {
            var status = _owner.LocalStatus();
            _statuses[LocalIp] = status;
            bool busy = IsDraggingVolume(LocalIp) || _pendingVolumes.ContainsKey(LocalIp) || _volumeSending.Contains(LocalIp);
            if (!busy) _volumes[LocalIp] = status.Volume;
            ApplyNowPlaying(LocalIp);
            ApplyVolume(LocalIp);
        }

        private Control BuildLocalPlayer()
        {
            var (shuffle, shuffleIcon) = BarButton(Icons.Shuffle, "Shuffle");
            var (previous, _) = BarButton(Icons.Previous, "Previous");
            var (playPause, playPauseIcon) = BarPlayButton();
            var (next, _) = BarButton(Icons.Next, "Next");
            var (repeat, repeatIcon) = BarButton(Icons.Repeat, "Repeat");
            shuffle.Click += (_, _) => _owner.ToggleLocalShuffle();
            repeat.Click += (_, _) => _owner.CycleLocalRepeat();
            previous.Click += (_, _) => _owner.LocalPrevious();
            playPause.Click += (_, _) => _owner.LocalPlayPause();
            next.Click += (_, _) => _owner.LocalNext();

            var title = new ScrollingText { FontWeight = FontWeight.SemiBold };
            var artist = new ScrollingText { Classes = { "muted", "small" } }.HideWhenEmpty();

            var positionRow = BuildPositionRow(seconds =>
            {
                _owner.LocalSeek(seconds);
                return Task.CompletedTask;
            }, out var position, out var elapsed, out var total);

            var (mute, muteIcon) = IconButton(Icons.Volume);
            var slider = new LevelSlider { VerticalAlignment = VerticalAlignment.Center, WheelChangesValue = false };
            var value = new TextBlock { Classes = { "muted", "small" }, VerticalAlignment = VerticalAlignment.Center };
            slider.ValueChanged += (_, _) =>
            {
                value.Text = slider.Value.ToString();
                if (!_localVolumeUpdating) _owner.SetLocalVolume(slider.Value);
            };
            mute.Click += (_, _) => _owner.ToggleLocalMute();
            var volume = new VolumeControls(slider, value, mute, muteIcon);
            var volumeRow = BarVolume(volume, "Volume on this computer");

            var art = new ArtworkView { PlaceholderIcon = Icons.Music };
            _localControls = new LocalPlayerControls(title, artist, playPauseIcon, shuffle, shuffleIcon, repeat, repeatIcon, previous, playPause, next,
                positionRow, position, elapsed, total, volume, art);
            return PlayerBarLayout(art, title, artist, new StackPanel { Children = { shuffle, previous, playPause, next, repeat } }, positionRow, volumeRow);
        }

        private async Task LoadLocalArtAsync(ArtworkView view, string url)
        {
            var bitmap = await _owner.LoadThumbnailAsync(url, (int)(LibraryArtSize * 2), () => view.ImageUrl == url);
            if (bitmap == null) return;
            if (view.ImageUrl != url || _localControls?.Art != view)
            {
                bitmap.Dispose();
                return;
            }
            view.Bitmap = bitmap;
        }

        private void ApplyLocalPlayer()
        {
            if (_localControls is not { } c) return;
            var track = _owner.LocalNowPlaying;
            var shown = _owner.LocalStatus();
            c.Title.Text = track == null ? "Nothing playing" : shown.Title;
            string artUrl = track == null ? string.Empty : shown.ArtUrl;
            if (artUrl != c.Art.ImageUrl)
            {
                c.Art.ImageUrl = artUrl;
                var old = c.Art.Bitmap;
                c.Art.Bitmap = null;
                old?.Dispose();
                if (artUrl.Length > 0) _ = LoadLocalArtAsync(c.Art, artUrl);
            }
            c.Artist.Text = track == null ? "Pick music above to play it on this computer"
                : string.Join("  ·  ", new[] { shown.Artist, shown.Album }.Where(t => t.Length > 0));
            ToolTip.SetTip(c.Title, track == null ? null : shown.Title);
            Icons.SetPlayPause(c.PlayPauseIcon, _owner.LocalPlaying);
            c.PlayPause.IsEnabled = c.Previous.IsEnabled = c.Next.IsEnabled = track != null;

            bool shuffle = _owner.LocalShuffle;
            int repeat = _owner.LocalRepeat;
            SetActive(c.ShuffleIcon, shuffle);
            SetActive(c.RepeatIcon, repeat > 0);
            c.RepeatIcon.Data = repeat == 1 ? Icons.RepeatOnce : Icons.Repeat;
            ToolTip.SetTip(c.Shuffle, shuffle ? "Shuffle is on" : "Shuffle is off");
            ToolTip.SetTip(c.Repeat, repeat switch { 1 => "Repeat one", 2 => "Repeat all", _ => "Repeat is off" });

            int durationMs = _owner.LocalDurationMs;
            c.PositionRow.IsVisible = _owner.LocalPlayerActive && durationMs > 0;
            if (c.PositionRow.IsVisible)
            {
                c.Position.Maximum = Math.Max(1, durationMs / 1000);
                c.Total.Text = FormatTime(durationMs / 1000);
                ShowLocalPosition(c);
            }

            _localVolumeUpdating = true;
            if (!c.Volume.Slider.IsDragging) c.Volume.Slider.Value = _owner.LocalVolume;
            c.Volume.Value.Text = _owner.LocalVolume.ToString();
            _localVolumeUpdating = false;
            c.Volume.MuteIcon.Data = _owner.LocalMuted ? Icons.Mute : Icons.Volume;
            ToolTip.SetTip(c.Volume.Mute, _owner.LocalMuted ? "Unmute" : "Mute");
        }

        private void ShowLocalPosition(LocalPlayerControls c)
        {
            if (c.Position.IsDragging) return;
            int seconds = Math.Clamp(_owner.LocalPositionMs / 1000, 0, c.Position.Maximum);
            c.Position.Value = seconds;
            c.Elapsed.Text = FormatTime(seconds);
        }

        private void AdvanceLocalPlayer()
        {
            if (_localControls is not { } c || !_owner.LocalPlaying) return;
            if (!c.PositionRow.IsVisible && _owner.LocalDurationMs > 0) ApplyLocalPlayer();
            else ShowLocalPosition(c);
        }
    }
}
