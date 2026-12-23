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

        private sealed record LocalPlayerControls(PlayerBar Bar, VolumeControls Volume);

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
            var bar = new PlayerBar(_owner, seconds =>
            {
                _owner.LocalSeek(seconds);
                return Task.CompletedTask;
            });
            bar.Art.PlaceholderIcon = Icons.Music;
            bar.Queue.IsVisible = false;
            bar.Shuffle.Click += (_, _) => _owner.ToggleLocalShuffle();
            bar.Repeat.Click += (_, _) => _owner.CycleLocalRepeat();
            bar.Previous.Click += (_, _) => _owner.LocalPrevious();
            bar.PlayPause.Click += (_, _) => _owner.LocalPlayPause();
            bar.Next.Click += (_, _) => _owner.LocalNext();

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
            bar.Volumes.Children.Add(BarVolume(volume, "Volume on this computer"));
            _localControls = new LocalPlayerControls(bar, volume);
            return bar.Root;
        }

        private async Task LoadLocalArtAsync(ArtworkView view, string url)
        {
            var bitmap = await _owner.LoadThumbnailAsync(url, (int)(LibraryArtSize * 2), () => view.ImageUrl == url);
            if (bitmap == null) return;
            if (view.ImageUrl != url || _localControls?.Bar.Art != view)
            {
                bitmap.Dispose();
                return;
            }
            view.Bitmap = bitmap;
        }

        private void ApplyLocalPlayer()
        {
            if (_localControls is not { } c) return;
            var bar = c.Bar;
            var track = _owner.LocalNowPlaying;
            var shown = _owner.WithOnlineArtwork(_owner.LocalStatus());
            bar.Title.Text = track == null ? Loc.T("Nothing playing") : shown.Title;
            string artUrl = track == null ? string.Empty : shown.ArtUrl;
            if (artUrl != bar.Art.ImageUrl)
            {
                bar.Art.ImageUrl = artUrl;
                var old = bar.Art.Bitmap;
                bar.Art.Bitmap = null;
                old?.Dispose();
                if (artUrl.Length > 0) _ = LoadLocalArtAsync(bar.Art, artUrl);
            }
            bar.ArtistSource.Text = track == null ? Loc.T("Pick music above to play it on this computer")
                : string.Join("  ·  ", new[] { shown.Artist, shown.Album }.Where(t => t.Length > 0));
            bar.Device = track == null ? string.Empty : Loc.T(LocalName);
            bar.Quality.Text = track == null ? string.Empty : _owner.NowPlayingTexts(shown, LocalIp, false).Detail;
            ToolTip.SetTip(bar.Title, track == null ? null : shown.Title);
            bar.ShowPlaying(_owner.LocalPlaying, track != null);
            bar.PlayPause.IsEnabled = bar.Previous.IsEnabled = bar.Next.IsEnabled = track != null;
            bar.ShowShuffle(_owner.LocalShuffle);
            bar.ShowRepeat(_owner.LocalRepeat);
            bar.ShowProgress(_owner.LocalPositionMs, _owner.LocalPlayerActive ? _owner.LocalDurationMs : 0);

            _localVolumeUpdating = true;
            if (!c.Volume.Slider.IsDragging) c.Volume.Slider.Value = _owner.LocalVolume;
            c.Volume.Value.Text = _owner.LocalVolume.ToString();
            _localVolumeUpdating = false;
            c.Volume.MuteIcon.Data = _owner.LocalMuted ? Icons.Mute : Icons.Volume;
            ToolTip.SetTip(c.Volume.Mute, _owner.LocalMuted ? "Unmute" : "Mute");
        }

        private void AdvanceLocalPlayer()
        {
            if (_localControls is not { } c || !_owner.LocalPlaying) return;
            c.Bar.ShowProgress(_owner.LocalPositionMs, _owner.LocalPlayerActive ? _owner.LocalDurationMs : 0);
        }
    }
}
