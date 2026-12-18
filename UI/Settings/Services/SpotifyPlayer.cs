using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class SpotifyPage
        {
            private static readonly TimeSpan PlayerPoll = TimeSpan.FromSeconds(3);
            private static readonly TimeSpan AfterCommand = TimeSpan.FromMilliseconds(700);
            private const double BarArt = 72;

            private readonly DispatcherTimer _playerTimer = new() { Interval = PlayerPoll };
            private SpotifyPlayerState? _player;
            private bool? _pendingShuffle;
            private bool _pageShown;
            private int _playerVersion;
            private readonly List<(string Uri, TextBlock Title)> _rowTitles = [];
            private (SpotifyPlayback Context, PathIcon Play, PathIcon Shuffle)? _detailActions;

            private readonly Border _playerBar = new()
            {
                Background = Palette.Card, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8), Margin = new Thickness(0, 12, 12, 0), IsVisible = false
            };
            private readonly Image _barArt = new() { Stretch = Stretch.UniformToFill };
            private string _barArtUrl = string.Empty;
            private Bitmap? _barBitmap;
            private readonly TextBlock _barTitle = new ScrollingText { FontWeight = FontWeight.SemiBold };
            private readonly TextBlock _barArtist = new ScrollingText { Classes = { "muted", "small" } }.HideWhenEmpty();
            private PathIcon _barPlay = new();
            private PathIcon _barShuffle = new();
            private PathIcon _barRepeat = new();
            private readonly Button _barDjPicks = Pill("Different picks");
            private Button? _barQueue;
            private const int QueueShown = 20;
            private const double BarVolumeWidth = 120;
            private static readonly TimeSpan VolumeHold = TimeSpan.FromSeconds(4);
            private readonly LevelSlider _barVolume = new()
            {
                Width = BarVolumeWidth, MinWidth = 0, Margin = new Thickness(4, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, WheelChangesValue = false
            };
            private readonly TextBlock _barVolumeValue = new() { Classes = { "muted", "small" }, MinWidth = 26, VerticalAlignment = VerticalAlignment.Center };
            private StackPanel? _barVolumeRow;
            private readonly Panel _barDeviceVolume = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            private PathIcon? _barVolumeIcon;
            private DateTime _barVolumeTouched = DateTime.MinValue;
            private bool _barVolumeShowing;
            private int _barVolumeBeforeMute;
            private bool _barDeviceLocked;
            private Grid? _barPositionRow;
            private LevelSlider? _barSlider;
            private TextBlock? _barElapsed;
            private TextBlock? _barTotal;
            private DateTime _barProgressAt = DateTime.UtcNow;
            private readonly TextBlock _barQuality = new();
            private string? _barQualityUri;
            private readonly DispatcherTimer _barTick = new() { Interval = TimeSpan.FromSeconds(1) };

            private Control BuildPlayerBar()
            {
                _playerTimer.Tick += async (_, _) => await RefreshPlayerAsync();
                var art = new Border
                {
                    Width = BarArt, Height = BarArt, CornerRadius = new CornerRadius(4), ClipToBounds = true, Background = Palette.Input, Child = _barArt
                };
                var words = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0), Children = { _barTitle, LineWithQuality(_barArtist, _barQuality, null) }
                };
                var (shuffle, shuffleIcon) = BarButton(Icons.Shuffle, "Shuffle", ToggleShuffleAsync);
                var (previous, _) = BarButton(Icons.Previous, "Previous", () => PlaybackCommandAsync(window._owner.SpotifyPreviousAsync));
                var play = PlayCircle(38, TogglePlayingAsync, light: true);
                var (next, _) = BarButton(Icons.Next, "Next", () => PlaybackCommandAsync(window._owner.SpotifyNextAsync));
                var (repeat, repeatIcon) = BarButton(Icons.Repeat, "Repeat", CycleRepeatAsync);
                var (queue, _) = BarButton(Icons.Queue, "Up next", ShowQueueAsync);
                _barQueue = queue;
                _barShuffle = shuffleIcon;
                _barRepeat = repeatIcon;
                _barPlay = (PathIcon)play.Child!;
                _barDjPicks.IsVisible = false;
                _barDjPicks.VerticalAlignment = VerticalAlignment.Center;
                _barDjPicks.Margin = new Thickness(0, 0, 10, 0);
                ToolTip.SetTip(_barDjPicks, "Asks the DJ for a different style of music, like \"Get different DJ picks\" in the Spotify app");
                _barDjPicks.Click += async (_, _) =>
                {
                    if (_player is not { DeviceName.Length: > 0 } player) return;
                    _status.Text = "Asking the DJ for different picks…";
                    await PlaybackCommandAsync(() => window._owner.SpotifyPlayAsync(player.DeviceName, PlaybackFor(SpotifyDj)));
                    _status.Text = string.Empty;
                };
                var (mute, muteIcon) = BarButton(Icons.Volume, "Mute", ToggleBarMuteAsync);
                _barVolumeIcon = muteIcon;
                _barVolume.ValueChanged += (_, _) =>
                {
                    _barVolumeValue.Text = _barVolume.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if (_barVolumeShowing) return;
                    _barVolumeTouched = DateTime.UtcNow;
                };
                _barVolume.ValueCommitted += async (_, _) => await SetBarVolumeAsync(_barVolume.Value);
                _barVolumeRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), IsVisible = false,
                    Children = { mute, _barVolume, _barVolumeValue }
                };
                ToolTip.SetTip(_barVolumeRow, "Spotify's volume for the device it's playing on");
                var controls = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center,
                    Children = { _barDjPicks, shuffle, previous, play, next, repeat, queue }
                };
                _barPositionRow = BuildPositionRow(SeekBarAsync, out var slider, out var elapsed, out var total);
                _barSlider = slider;
                _barElapsed = elapsed;
                _barTotal = total;

                _barTick.Tick += (_, _) => ShowBarProgress();
                _barDeviceVolume.Margin = default;
                _barVolumeRow.Margin = default;
                var volumes = new StackPanel { Orientation = Orientation.Horizontal, Children = { _barDeviceVolume, _barVolumeRow } };
                _playerBar.Child = BarLayout(art, words, controls, _barPositionRow, volumes);
                return _playerBar;
            }

            private void ShowBarQuality()
            {
                string? ip = SpotifyDeviceIp(_player?.DeviceName);
                string target = ip == null ? string.Empty : window.TargetOf(ip);
                _barQuality.Text = ip != null && _player?.Item != null && window._statuses.TryGetValue(target, out var status)
                    ? window._owner.NowPlayingTexts(status, target, target != ip).Detail
                    : string.Empty;
            }

            private async Task RefreshBarQualityAsync()
            {
                await Task.Delay(TimeSpan.FromSeconds(2));
                if (SpotifyDeviceIp(_player?.DeviceName) == null) return;
                await window.RefreshDeviceStatusesAsync();
                ShowBarQuality();
            }

            private void ShowBarProgress()
            {
                if (_barPositionRow == null || _barSlider == null) return;
                if (_player is not { Item.DurationMs: > 0 } player)
                {
                    _barPositionRow.IsVisible = false;
                    return;
                }
                _barPositionRow.IsVisible = true;
                int max = player.Item.DurationMs / 1000;
                if (_barSlider.Maximum != max) _barSlider.Maximum = max;
                if (_barTotal != null) _barTotal.Text = FormatTime(max);
                if (_barSlider.IsDragging) return;
                int ms = player.ProgressMs + (player.Playing ? (int)(DateTime.UtcNow - _barProgressAt).TotalMilliseconds : 0);
                int seconds = Math.Clamp(ms / 1000, 0, max);
                _barSlider.Value = seconds;
                if (_barElapsed != null) _barElapsed.Text = FormatTime(seconds);
            }

            private async Task SeekBarAsync(int seconds)
            {
                if (_player != null)
                {
                    _player = _player with { ProgressMs = seconds * 1000 };
                    _barProgressAt = DateTime.UtcNow;
                }
                await PlaybackCommandAsync(() => window._owner.SpotifySeekAsync(seconds * 1000));
                RefreshPlayerSoon();
            }

            private async Task ShowQueueAsync()
            {
                if (_barQueue is not { } anchor) return;
                var queue = await window._owner.SpotifyQueueListAsync();
                if (queue == null)
                {
                    await Dialogs.MessageAsync(window, "Spotify didn't answer. Check your internet connection and try again.", window._scale);
                    return;
                }
                static string Line(SpotifyItem item) => item.Subtitle.Length > 0 ? $"{item.Name}  ·  {item.Subtitle}" : item.Name;
                var choices = new List<DropdownChoice>();
                if (queue.Current is { } current)
                {
                    choices.Add(DropdownHeading("Now playing"));
                    choices.Add(new DropdownChoice(Line(current), true, false, () => Task.CompletedTask));
                }
                choices.Add(DropdownHeading("Next up"));
                if (queue.Next.Count == 0) choices.Add(new DropdownChoice("Nothing queued", false, false, () => Task.CompletedTask));
                foreach (var item in queue.Next.Take(QueueShown))
                    choices.Add(new DropdownChoice(Line(item), false, false, () => Task.CompletedTask));
                if (anchor.GetVisualRoot() != null) window.ShowDropdown(anchor, choices);
            }

            private static (Button Button, PathIcon Icon) BarButton(StreamGeometry icon, string tip, Func<Task> click)
            {
                var (button, path) = IconButton(icon);
                ToolTip.SetTip(button, tip);
                button.Click += async (_, _) => await click();
                return (button, path);
            }

            private void UpdatePolling(bool shown)
            {
                _pageShown = shown;
                bool run = shown && window._owner.SpotifyEnabled && window._owner.SpotifyLinked;
                if (run && !_playerTimer.IsEnabled)
                {
                    _playerTimer.Start();
                    _barTick.Start();
                    _ = RefreshPlayerAsync();
                }
                else if (!run)
                {
                    _playerTimer.Stop();
                    _barTick.Stop();
                    _playerBar.IsVisible = false;
                }
            }

            private async Task RefreshPlayerAsync()
            {
                int version = ++_playerVersion;
                var player = await window._owner.SpotifyPlayerAsync();
                if (version != _playerVersion || player == null) return;
                _player = player;
                _barProgressAt = DateTime.UtcNow;
                ApplyPlayer();
            }

            private void RefreshPlayerSoon() => DispatcherTimer.RunOnce(() => _ = RefreshPlayerAsync(), AfterCommand);

            private bool IsCurrent(SpotifyPlayback context) =>
                _player?.Item is { } item && (context.ContextUri != null ? _player.ContextUri == context.ContextUri : context.Uris?.Contains(item.Uri) == true);

            private bool ShuffleOn => _pendingShuffle ?? _player?.Shuffle ?? false;

            private void ApplyPlayer()
            {
                var player = _player;
                var item = player?.Item;
                bool dj = player?.ContextUri == SpotifyDj.Uri;
                RefreshQueueList(item?.Uri);
                ShowBarProgress();
                ShowBarQuality();
                if (item?.Uri != _barQualityUri)
                {
                    _barQualityUri = item?.Uri;
                    _ = RefreshBarQualityAsync();
                }
                _barDjPicks.IsVisible = dj;
                _playerBar.IsVisible = _pageShown && (item != null || dj);
                if (item == null && dj && player != null)
                {
                    _barTitle.Text = "DJ";
                    _barArtist.Text = player.DeviceName.Length > 0 ? $"Talking  ·  on {player.DeviceName}" : "Talking";
                    _barPlay.Data = player.Playing ? Icons.Pause : Icons.Play;
                }
                if (item != null && player != null)
                {
                    _barTitle.Text = item.Name;
                    _barArtist.Text = string.Join("  ·  ", new[] { item.Subtitle, player.DeviceName.Length > 0 ? $"on {player.DeviceName}" : string.Empty }.Where(s => s.Length > 0));
                    _barPlay.Data = player.Playing ? Icons.Pause : Icons.Play;
                    _barRepeat.Data = player.Repeat == "track" ? Icons.RepeatOnce : Icons.Repeat;
                    _barRepeat.Foreground = player.Repeat == "off" ? Palette.Text : Green;
                    if (item.ImageUrl != _barArtUrl) _ = LoadBarArtAsync(item.ImageUrl);
                }
                ApplyBarVolume(player?.Volume);
                _barShuffle.Foreground = ShuffleOn ? Green : Palette.Text;
                foreach (var (uri, title) in _rowTitles) title.Foreground = item?.Uri == uri ? Green : Palette.Text;
                if (_detailActions is var (context, play, shuffle))
                {
                    play.Data = IsCurrent(context) && player?.Playing == true ? Icons.Pause : Icons.Play;
                    shuffle.Foreground = ShuffleOn ? Green : Palette.TextMuted;
                }
            }

            private string? SpotifyDeviceIp(string? deviceName) =>
                string.IsNullOrEmpty(deviceName) ? null
                : window._owner.AllDevices.FirstOrDefault(d => d.Name.Equals(deviceName, StringComparison.OrdinalIgnoreCase)).Ip;

            private void ApplyDeviceVolume(string? ip)
            {
                bool locked = ip != null && window._owner.IsDeviceLocked(ip);
                if (ip != window._spotifyVolumeIp || (ip != null && window._spotifyVolume == null) || locked != _barDeviceLocked)
                {
                    _barDeviceLocked = locked;
                    window._spotifyVolumeIp = ip;
                    window._spotifyVolume = null;
                    _barDeviceVolume.Children.Clear();
                    if (ip != null)
                    {
                        var controls = window.CreateVolumeControls(ip);
                        controls.Slider.Width = BarVolumeWidth;
                        controls.Slider.MinWidth = 0;
                        controls.Slider.Margin = new Thickness(4, 0, 6, 0);
                        controls.Value.MinWidth = 26;
                        var row = VolumeRow(controls);
                        row.Margin = default;
                        row.IsEnabled = !window._owner.IsDeviceLocked(ip);
                        ToolTip.SetTip(row, $"Volume of {window.DeviceName(ip)}");
                        _barDeviceVolume.Children.Add(row);
                        window._spotifyVolume = controls;
                        _ = window.RefreshVolumesAsync();
                    }
                }
                _barDeviceVolume.IsVisible = ip != null;
                if (ip != null && window._spotifyVolume != null) window.ApplyVolumeTo(ip, window._spotifyVolume);
            }

            private void ApplyBarVolume(int? volume)
            {
                if (_barVolumeRow == null) return;
                string? ip = SpotifyDeviceIp(_player?.DeviceName);
                ApplyDeviceVolume(ip);
                if (ip != null) volume = null;
                _barVolumeRow.IsVisible = volume != null;
                if (volume is not { } level || _barVolume.IsDragging || DateTime.UtcNow - _barVolumeTouched < VolumeHold) return;
                _barVolumeShowing = true;
                _barVolume.Value = level;
                _barVolumeShowing = false;
                _barVolumeValue.Text = level.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (_barVolumeIcon != null) _barVolumeIcon.Data = level == 0 ? Icons.Mute : Icons.Volume;
            }

            private async Task SetBarVolumeAsync(int volume)
            {
                _barVolumeTouched = DateTime.UtcNow;
                if (_barVolumeIcon != null) _barVolumeIcon.Data = volume == 0 ? Icons.Mute : Icons.Volume;
                if (await window._owner.SpotifyVolumeAsync(volume) is { } problem) _status.Text = problem;
                _barVolumeTouched = DateTime.UtcNow;
            }

            private async Task ToggleBarMuteAsync()
            {
                int now = _barVolume.Value;
                int target = now > 0 ? 0 : Math.Max(_barVolumeBeforeMute, 1);
                if (now > 0) _barVolumeBeforeMute = now;
                _barVolumeShowing = true;
                _barVolume.Value = target;
                _barVolumeShowing = false;
                _barVolumeValue.Text = target.ToString(System.Globalization.CultureInfo.InvariantCulture);
                await SetBarVolumeAsync(target);
            }

            private async Task LoadBarArtAsync(string url)
            {
                _barArtUrl = url;
                var bitmap = url.Length > 0 ? await window._owner.LoadThumbnailAsync(url, (int)(BarArt * 2), () => _barArtUrl == url) : null;
                if (_barArtUrl != url)
                {
                    bitmap?.Dispose();
                    return;
                }
                var old = _barBitmap;
                _barBitmap = bitmap;
                _barArt.Source = bitmap;
                old?.Dispose();
            }

            private void ClearPlayer()
            {
                _playerTimer.Stop();
                _barTick.Stop();
                _barArt.Source = null;
                _barBitmap?.Dispose();
                _barBitmap = null;
                _barArtUrl = string.Empty;
            }

            private async Task PlaybackCommandAsync(Func<Task<string?>> command, string? done = null)
            {
                if (SpotifyDeviceIp(_player?.DeviceName) is { } ip && await window.RefuseLockedAsync(ip)) return;
                await CommandAsync(command, done);
            }

            private async Task CommandAsync(Func<Task<string?>> command, string? done = null)
            {
                string? problem = await command();
                if (problem != null)
                {
                    await Dialogs.MessageAsync(window, problem, window._scale);
                    return;
                }
                if (done != null) _status.Text = done;
                RefreshPlayerSoon();
            }

            private async Task TogglePlayingAsync()
            {
                if (_player?.Item == null) return;
                await PlaybackCommandAsync(_player.Playing ? window._owner.SpotifyPauseAsync : window._owner.SpotifyResumeAsync);
            }

            private async Task ToggleShuffleAsync()
            {
                bool wanted = !ShuffleOn;
                if (_player?.Item == null)
                {
                    _pendingShuffle = wanted;
                    ApplyPlayer();
                    return;
                }
                _pendingShuffle = null;
                await PlaybackCommandAsync(() => window._owner.SpotifyShuffleAsync(wanted));
            }

            private async Task CycleRepeatAsync()
            {
                string next = (_player?.Repeat ?? "off") switch { "off" => "context", "context" => "track", _ => "off" };
                await PlaybackCommandAsync(() => window._owner.SpotifyRepeatAsync(next));
            }

            private async Task AfterPlayStartedAsync()
            {
                if (_pendingShuffle is { } shuffle)
                {
                    _pendingShuffle = null;
                    await window._owner.SpotifyShuffleAsync(shuffle);
                }
                RefreshPlayerSoon();
            }

            private async Task PlayOrToggleAsync(SpotifyPlayback context, string what)
            {
                if (IsCurrent(context) && _player != null)
                {
                    await PlaybackCommandAsync(_player.Playing ? window._owner.SpotifyPauseAsync : window._owner.SpotifyResumeAsync);
                    return;
                }
                await PlayAsync(context, what);
            }

            private async Task PlayTrackOrToggleAsync(SpotifyItem track, SpotifyPlayback playback)
            {
                if (_player?.Item?.Uri == track.Uri)
                {
                    await PlaybackCommandAsync(_player.Playing ? window._owner.SpotifyPauseAsync : window._owner.SpotifyResumeAsync);
                    return;
                }
                await PlayAsync(playback, track.Name);
            }

            private Control ActionRow(SpotifyItem shown, SpotifyPlayback context, SpotifyDetail detail)
            {
                var play = PlayCircle(56, () => PlayOrToggleAsync(context, shown.Name));
                var (shuffle, shuffleIcon) = IconButton(Icons.Shuffle);
                shuffleIcon.Width = shuffleIcon.Height = 30;
                ToolTip.SetTip(shuffle, "Shuffle");
                shuffle.Click += async (_, _) => await ToggleShuffleAsync();
                var (more, moreIcon) = IconButton(Icons.More);
                moreIcon.Width = moreIcon.Height = 28;
                ToolTip.SetTip(more, $"More options for {shown.Name}");
                more.Click += async (_, _) => await ShowContextMenuAsync(more, shown, detail);
                _detailActions = (context, (PathIcon)play.Child!, shuffleIcon);
                ApplyPlayer();
                return new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 18, Margin = new Thickness(0, 0, 0, 20), Children = { play, shuffle, more }
                };
            }

            private Button MoreButton(SpotifyItem track, bool inAlbum, int? playlistPosition = null)
            {
                var (more, icon) = IconButton(Icons.More);
                icon.Width = icon.Height = 18;
                icon.Foreground = Palette.TextMuted;
                more.VerticalAlignment = VerticalAlignment.Center;
                more.HorizontalAlignment = HorizontalAlignment.Right;
                ToolTip.SetTip(more, $"More options for {track.Name}");
                more.Tapped += (_, e) => e.Handled = true;
                more.Click += async (_, _) => await ShowTrackMenuAsync(more, track, inAlbum, playlistPosition);
                return more;
            }

            private async Task ShowTrackMenuAsync(Control anchor, SpotifyItem track, bool inAlbum, int? playlistPosition = null)
            {
                bool episode = track.Kind == "episode";
                bool saved = await window._owner.SpotifySavedAsync(track.Uri) == true;
                var choices = new List<DropdownChoice>();
                if (!episode) choices.Add(DropdownAction("Add to playlist…", () => ShowPlaylistPickerAsync(anchor, [track.Uri], track.Name)));
                choices.Add(DropdownAction(episode ? saved ? "Remove from Your Episodes" : "Save to Your Episodes" : saved ? "Remove from Liked Songs" : "Add to Liked Songs",
                    () => CommandAsync(() => window._owner.SpotifySaveAsync(track.Uri, !saved),
                        saved ? $"Removed {track.Name} from {(episode ? "Your Episodes" : "Liked Songs")}" : $"Added {track.Name} to {(episode ? "Your Episodes" : "Liked Songs")}")));
                choices.Add(DropdownAction("Add to queue", () => PlaybackCommandAsync(() => window._owner.SpotifyQueueAsync([track.Uri]), $"Added {track.Name} to the queue")));
                if (track.ArtistId.Length > 0)
                    choices.Add(DropdownAction("Go to artist", () => OpenAsync(new SpotifyItem("artist", track.ArtistId, $"spotify:artist:{track.ArtistId}", track.ArtistName, "Artist", string.Empty))));
                if (!inAlbum && track.AlbumId.Length > 0)
                    choices.Add(DropdownAction("Go to album", () => OpenAsync(new SpotifyItem("album", track.AlbumId, $"spotify:album:{track.AlbumId}", track.Album, string.Empty, string.Empty))));
                choices.Add(DropdownAction(episode ? "Copy episode link" : "Copy song link", () => CopyLinkAsync(track)));
                if (playlistPosition is int position && _editingPlaylist is { } playlist)
                {
                    choices.Add(DropdownHeading(playlist.Name));
                    if (position > 0) choices.Add(DropdownAction("Move up", () => MoveInPlaylistAsync(playlist, track, position, position - 1)));
                    if (position < _editingCount - 1) choices.Add(DropdownAction("Move down", () => MoveInPlaylistAsync(playlist, track, position, position + 1)));
                    choices.Add(DropdownAction("Remove from this playlist", () => RemoveFromPlaylistAsync(playlist, track)));
                }
                window.ShowDropdown(anchor, choices);
            }

            private async Task ShowContextMenuAsync(Control anchor, SpotifyItem shown, SpotifyDetail detail)
            {
                var choices = new List<DropdownChoice>();
                var uris = detail.Tracks.Select(t => t.Uri).ToList();
                if (uris.Count > 0)
                    choices.Add(DropdownAction("Add to queue", () => PlaybackCommandAsync(() => window._owner.SpotifyQueueAsync(uris), $"Added {shown.Name} to the queue")));
                if (shown.Kind is "album" && uris.Count > 0)
                    choices.Add(DropdownAction("Add to playlist…", () => ShowPlaylistPickerAsync(anchor, uris, shown.Name)));
                if (window._owner.SpotifyCanEdit(shown))
                {
                    choices.Add(DropdownAction("Edit details…", () => EditPlaylistAsync(shown)));
                    choices.Add(DropdownAction("Change picture…", () => ChangeCoverAsync(shown)));
                }
                if (shown.Kind == "artist")
                {
                    bool following = await window._owner.SpotifySavedAsync(shown.Uri) == true;
                    choices.Add(DropdownAction(following ? "Unfollow" : "Follow",
                        () => CommandAsync(() => window._owner.SpotifyFollowArtistAsync(shown.Id, !following),
                            following ? $"Unfollowed {shown.Name}" : $"Following {shown.Name}")));
                }
                if (shown.Kind is "album" or "playlist" or "show")
                {
                    bool saved = await window._owner.SpotifySavedAsync(shown.Uri) == true;
                    choices.Add(DropdownAction(saved ? "Remove from Your Library" : "Save to Your Library",
                        () => CommandAsync(() => window._owner.SpotifySaveAsync(shown.Uri, !saved),
                            saved ? $"Removed {shown.Name} from Your Library" : $"Saved {shown.Name} to Your Library")));
                }
                if (shown.Kind == "album" && shown.ArtistId.Length > 0)
                    choices.Add(DropdownAction("Go to artist", () => OpenAsync(new SpotifyItem("artist", shown.ArtistId, $"spotify:artist:{shown.ArtistId}", shown.ArtistName, "Artist", string.Empty))));
                choices.Add(DropdownAction("Copy link", () => CopyLinkAsync(shown)));
                if (shown.Kind is "album" or "playlist") choices.Add(DropdownAction("Save as preset…", () => SavePresetAsync(shown)));
                window.ShowDropdown(anchor, choices);
            }

            private async Task EditPlaylistAsync(SpotifyItem playlist)
            {
                _status.Text = "Loading the playlist…";
                var current = await window._owner.SpotifyPlaylistSettingsAsync(playlist.Id);
                _status.Text = string.Empty;
                if (current == null)
                {
                    await Dialogs.MessageAsync(window, "Spotify didn't answer. Check your internet connection and try again.", window._scale);
                    return;
                }
                var name = new TextBox { Text = current.Name, Width = 360 };
                var description = new TextBox { Text = current.Description, Width = 360, Height = 80, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
                var isPublic = new ToggleSwitch { IsChecked = current.Public };
                var collaborative = new ToggleSwitch { IsChecked = current.Collaborative };
                isPublic.IsCheckedChanged += (_, _) => { if (isPublic.IsChecked == true) collaborative.IsChecked = false; };
                collaborative.IsCheckedChanged += (_, _) => { if (collaborative.IsChecked == true) isPublic.IsChecked = false; };
                var publicRow = ToggleRow("Public", isPublic);
                ToolTip.SetTip(publicRow, "Anyone can find and play a public playlist. A private one is only shown to you and the people you share it with.");
                var collaborativeRow = ToggleRow("Collaborative", collaborative);
                ToolTip.SetTip(collaborativeRow, "People you share the playlist with can add and remove songs. Only private playlists can be collaborative.");
                var content = new StackPanel
                {
                    Spacing = 6, Width = 380,
                    Children =
                    {
                        new TextBlock { Text = "Edit playlist", FontWeight = FontWeight.SemiBold, FontSize = 16 },
                        new TextBlock { Text = "Name", Classes = { "muted" } }, name,
                        new TextBlock { Text = "Description", Classes = { "muted" } }, description,
                        publicRow, collaborativeRow
                    }
                };
                if (!await Dialogs.ChooseAsync(window, content, "Save", window._scale)) return;
                string newName = name.Text?.Trim() ?? string.Empty;
                if (newName.Length == 0)
                {
                    await Dialogs.MessageAsync(window, "A playlist needs a name.", window._scale);
                    return;
                }
                var settings = new SpotifyPlaylistSettings(newName, description.Text?.Trim() ?? string.Empty, isPublic.IsChecked == true, collaborative.IsChecked == true);
                _status.Text = $"Saving {newName}…";
                string? problem = await window._owner.SpotifyEditPlaylistAsync(playlist.Id, settings);
                _status.Text = problem == null ? $"Saved {newName}" : string.Empty;
                if (problem != null)
                {
                    await Dialogs.MessageAsync(window, problem, window._scale);
                    return;
                }
                await ReopenAsync(playlist with { Name = newName, Collaborative = settings.Collaborative && !settings.Public });
            }

            private async Task ChangeCoverAsync(SpotifyItem playlist)
            {
                var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = $"Choose a picture for {playlist.Name}", AllowMultiple = false,
                    FileTypeFilter = [new FilePickerFileType("Pictures") { Patterns = ["*.jpg", "*.jpeg", "*.png", "*.bmp", "*.webp", "*.gif"] }, FilePickerFileTypes.All]
                });
                if (files.Count == 0) return;
                byte[] data;
                try
                {
                    await using var stream = await files[0].OpenReadAsync();
                    using var copy = new MemoryStream();
                    await stream.CopyToAsync(copy);
                    data = copy.ToArray();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    await Dialogs.MessageAsync(window, "Wiim Control couldn't open that file.", window._scale);
                    return;
                }
                _status.Text = $"Uploading the picture for {playlist.Name}…";
                string? problem = await window._owner.SpotifyPlaylistCoverAsync(playlist.Id, data);
                _status.Text = problem == null ? $"Changed the picture of {playlist.Name}. Spotify can take a moment to show it." : string.Empty;
                if (problem != null) await Dialogs.MessageAsync(window, problem, window._scale);
                else DispatcherTimer.RunOnce(() => _ = ReopenAsync(playlist), TimeSpan.FromSeconds(3));
            }

            private async Task MoveInPlaylistAsync(SpotifyItem playlist, SpotifyItem track, int from, int to)
            {
                _status.Text = $"Moving {track.Name}…";
                string? problem = await window._owner.SpotifyMoveInPlaylistAsync(playlist.Id, from, to);
                _status.Text = problem == null ? $"Moved {track.Name} {(to < from ? "up" : "down")}" : string.Empty;
                if (problem != null) await Dialogs.MessageAsync(window, problem, window._scale);
                else await ReopenAsync(playlist);
            }

            private async Task RemoveFromPlaylistAsync(SpotifyItem playlist, SpotifyItem track)
            {
                if (!await Dialogs.ConfirmAsync(window, $"Remove {track.Name} from {playlist.Name}?", window._scale)) return;
                _status.Text = $"Removing {track.Name}…";
                string? problem = await window._owner.SpotifyRemoveFromPlaylistAsync(playlist.Id, track.Uri);
                _status.Text = problem == null ? $"Removed {track.Name} from {playlist.Name}" : string.Empty;
                if (problem != null) await Dialogs.MessageAsync(window, problem, window._scale);
                else await ReopenAsync(playlist);
            }

            private async Task ReopenAsync(SpotifyItem item)
            {
                if (_shown?.Uri != item.Uri) return;
                double offset = _scroll.Offset.Y;
                await ShowDetailAsync(item);
                _scroll.Offset = new Vector(0, offset);
            }

            private async Task SavePresetAsync(SpotifyItem shown)
            {
                string? preferred = AmpOf(_cboAmp) is { } amp && amp != ThisComputer ? amp : null;
                const string note = "A Spotify preset can only be saved while it plays, so this starts the music on the device first. " +
                                    "The device has to be in your Spotify devices.";
                if (await window.PickPresetSlotAsync(shown.Name, preferred, note) is not { } slot) return;
                string name = window.DeviceName(slot.Ip);
                var playback = new SpotifyPlayback(shown.Uri, null, null);
                _status.Text = $"Starting {shown.Name} on {name} to save it as preset {slot.Number}…";
                string? problem = await window._owner.SaveSpotifyPresetAsync(slot.Ip, slot.Number, shown, shown.ImageUrl,
                    () => _spotifyIds?.GetValueOrDefault(slot.Ip) is { } deviceId
                        ? window._owner.SpotifyPlayOnAsync(deviceId, name, playback)
                        : window._owner.SpotifyPlayAsync(name, playback));
                if (problem != null) _ = RefreshSpotifyDevicesAsync();
                await window.FinishPresetSaveAsync(slot, shown.Name, problem, _status);
            }

            private async Task ShowPlaylistPickerAsync(Control anchor, IReadOnlyList<string> uris, string what)
            {
                _status.Text = "Loading your playlists…";
                var playlists = await window._owner.SpotifyEditablePlaylistsAsync();
                _status.Text = string.Empty;
                if (playlists == null)
                {
                    await Dialogs.MessageAsync(window, "Spotify didn't answer. Check your internet connection and try again.", window._scale);
                    return;
                }
                var choices = new List<DropdownChoice> { DropdownHeading("Add to playlist"), DropdownAction("New playlist…", () => CreatePlaylistAsync(uris, what)) };
                foreach (var playlist in playlists)
                    choices.Add(DropdownAction(playlist.Name, () => CommandAsync(() => window._owner.SpotifyAddToPlaylistAsync(playlist.Id, uris), $"Added {what} to {playlist.Name}")));
                if (anchor.GetVisualRoot() != null) window.ShowDropdown(anchor, choices);
            }

            private async Task CreatePlaylistAsync(IReadOnlyList<string>? uris, string? what)
            {
                string? name = await Dialogs.PromptAsync(window, uris is { Count: > 0 } ? $"Name the new playlist for {what}:" : "Name the new playlist:",
                    string.Empty, window._scale);
                if (string.IsNullOrWhiteSpace(name)) return;
                _status.Text = $"Creating {name}…";
                var (playlist, problem) = await window._owner.SpotifyCreatePlaylistAsync(name);
                if (playlist != null && uris is { Count: > 0 }) problem = await window._owner.SpotifyAddToPlaylistAsync(playlist.Id, uris);
                _status.Text = string.Empty;
                if (problem != null || playlist == null)
                {
                    await Dialogs.MessageAsync(window, problem ?? "Spotify didn't create the playlist. Try again.", window._scale);
                    return;
                }
                _status.Text = uris is { Count: > 0 } ? $"Added {what} to the new playlist {name}" : $"Created the playlist {name}";
                if (_query.Length == 0 && _shown == null)
                {
                    ClearResults();
                    await ShowHomeAsync(_version);
                }
            }

            private async Task CopyLinkAsync(SpotifyItem item)
            {
                if (TopLevel.GetTopLevel(window)?.Clipboard is not { } clipboard) return;
                await clipboard.SetTextAsync(SpotifyLink(item));
                _status.Text = "Link copied";
            }
        }
    }
}
