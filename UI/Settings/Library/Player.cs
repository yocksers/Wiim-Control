using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double LibraryArtSize = 72;
        private const double LibraryPlayButtonSize = 38;
        private const double LibraryVolumeSliderWidth = 120;

        private static (Button Button, PathIcon Icon) BarButton(StreamGeometry geometry, string tip)
        {
            var (button, icon) = IconButton(geometry);
            button.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(button, tip);
            return (button, icon);
        }

        private static (Button Button, PathIcon Icon) BarPlayButton()
        {
            var icon = new PathIcon
            {
                Data = Icons.Play, Width = LibraryPlayButtonSize * 0.42, Height = LibraryPlayButtonSize * 0.42, Foreground = Palette.Window,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            Icons.SetPlayPause(icon, false);
            var button = new Button
            {
                Content = icon, Width = LibraryPlayButtonSize, Height = LibraryPlayButtonSize, CornerRadius = new CornerRadius(LibraryPlayButtonSize / 2),
                Background = Palette.Text, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
            };
            ToolTip.SetTip(button, "Play or pause");
            return (button, icon);
        }

        private static Control BarVolume(VolumeControls volume, string tip)
        {
            volume.Slider.Width = LibraryVolumeSliderWidth;
            volume.Slider.MinWidth = 0;
            volume.Slider.Margin = new Thickness(4, 0, 6, 0);
            volume.Value.MinWidth = 26;
            volume.Value.TextAlignment = TextAlignment.Left;
            var row = VolumeRow(volume);
            row.Margin = new Thickness(12, 0, 0, 0);
            row.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(row, tip);
            return row;
        }

        private const double QualityMaxWidth = 340;

        private static Grid LineWithQuality(Control artist, TextBlock detail, Control? playing)
        {
            detail.Classes.Set("dim", true);
            detail.Classes.Set("small", true);
            detail.TextTrimming = TextTrimming.CharacterEllipsis;
            detail.MaxWidth = QualityMaxWidth;
            detail.VerticalAlignment = VerticalAlignment.Center;
            var quality = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            if (playing != null)
            {
                playing.VerticalAlignment = VerticalAlignment.Center;
                playing.Margin = new Thickness(0, 0, 6, 0);
                quality.Children.Add(playing);
            }
            quality.Children.Add(detail);
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { artist, quality } };
            Grid.SetColumn(quality, 1);
            return line;
        }

        private static Control PlayerBarLayout(ArtworkView art, TextBlock title, Control artist, StackPanel controls, Grid progress, Control volume)
        {
            art.Width = art.Height = LibraryArtSize;
            art.PlaceholderSize = 20;
            art.CornerRadius = new CornerRadius(4);
            art.VerticalAlignment = VerticalAlignment.Center;
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, artist } };
            controls.Orientation = Orientation.Horizontal;
            controls.Spacing = 6;
            controls.VerticalAlignment = VerticalAlignment.Center;
            return BarLayout(art, words, controls, progress, volume);
        }

        private static Grid BarLayout(Control art, Control words, Control controls, Grid progress, Control volume)
        {
            words.Margin = new Thickness(0, 0, 12, 0);
            var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { words, controls } };
            Grid.SetColumn(controls, 1);
            progress.Margin = default;
            volume.Margin = new Thickness(16, 0, 0, 0);
            volume.VerticalAlignment = VerticalAlignment.Center;
            var bottom = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 4, 0, 0), Children = { progress, volume } };
            Grid.SetColumn(volume, 1);
            var right = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { top, bottom } };
            art.VerticalAlignment = VerticalAlignment.Center;
            var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Children = { art, right } };
            Grid.SetColumn(right, 1);
            return layout;
        }

        private readonly Border _libraryPlayer = new()
        {
            IsVisible = false, Background = Palette.Card, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8), Margin = new Thickness(0, 12, 12, 0)
        };
        private Control? _libraryPage;
        private string? _libraryPlayerKey;
        private string? _libraryPlayerIp;
        private NowPlayingControls? _libraryPlayerControls;
        private VolumeControls? _libraryVolume;

        private readonly List<Control> _playerPages = [];

        private static Grid PlayerBarHost(Control body)
        {
            body.Margin = new Thickness(body.Margin.Left, body.Margin.Top, body.Margin.Right + 12, body.Margin.Bottom);
            var host = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
            host.Children.Add(new ScrollViewer { Content = body });
            return host;
        }

        private void HookPlayerBar(Control page, Grid host, ComboBox picker)
        {
            _playerPages.Add(page);
            picker.SelectionChanged += (_, _) =>
            {
                if (page.IsVisible) ShowLibraryPlayer(AmpOf(picker));
            };
            page.PropertyChanged += (_, e) =>
            {
                if (e.Property != IsVisibleProperty || !page.IsVisible) return;
                HostLibraryPlayer(host, 1);
                ShowLibraryPlayer(AmpOf(picker));
                _ = RefreshDeviceStatusesAsync();
            };
        }

        private void HostLibraryPlayer(Panel host, int row)
        {
            if (_libraryPlayer.Parent == host) return;
            (_libraryPlayer.Parent as Panel)?.Children.Remove(_libraryPlayer);
            Grid.SetRow(_libraryPlayer, row);
            host.Children.Add(_libraryPlayer);
        }

        private void ShowLibraryPlayer(string? ip, bool local = false)
        {
            string? key = local ? LocalPlayerKey : ip == null ? null : $"{ip}|{_owner.IsDeviceLocked(ip)}";
            if (key == _libraryPlayerKey) return;
            _libraryPlayerKey = key;
            _libraryPlayerIp = local ? null : ip;
            _libraryPlayerControls = null;
            _libraryVolume = null;
            if (_localControls?.Art is { } oldArt)
            {
                var oldBitmap = oldArt.Bitmap;
                oldArt.Bitmap = null;
                oldBitmap?.Dispose();
            }
            _localControls = null;
            if (local)
            {
                _libraryPlayer.Child = BuildLocalPlayer();
                _libraryPlayer.IsVisible = true;
                ApplyLocalPlayer();
                return;
            }
            _libraryPlayer.Child = ip == null ? null : BuildLibraryPlayer(ip);
            _libraryPlayer.IsVisible = ip != null;
            if (ip != null && _statuses.ContainsKey(ip)) ApplyLibraryPlayer(ip);
            if (ip != null && _libraryVolume != null) ApplyVolumeTo(ip, _libraryVolume);
        }

        private Control BuildLibraryPlayer(string ip)
        {
            var bar = BuildLibraryBar(ip, () =>
            {
                if (_queuePage != null) ShowPage(_queuePage);
            }, true, out var controls, out var volume);
            _libraryPlayerControls = controls;
            _libraryVolume = volume;
            return bar;
        }

        private Control BuildLibraryBar(string ip, Action openQueue, bool coverOpensBigPlayer, out NowPlayingControls controls, out VolumeControls volume)
        {
            var (shuffle, shuffleIcon) = BarButton(Icons.Shuffle, "Shuffle");
            var (previous, _) = BarButton(Icons.Previous, "Previous");
            var (playPause, playPauseIcon) = BarPlayButton();
            var (next, _) = BarButton(Icons.Next, "Next");
            var (repeat, repeatIcon) = BarButton(Icons.Repeat, "Repeat");
            var (queue, _) = BarButton(Icons.Queue, "Up next");
            shuffle.IsVisible = repeat.IsVisible = false;
            shuffle.Click += async (_, _) => await ToggleShuffleAsync(ip);
            repeat.Click += async (_, _) => await CycleRepeatAsync(ip);
            previous.Click += async (_, _) => await TransportAsync(ip, "prev");
            playPause.Click += async (_, _) => await TransportAsync(ip, "onepause");
            next.Click += async (_, _) => await TransportAsync(ip, "next");
            queue.Click += (_, _) => openQueue();
            queue.IsVisible = _queuePage != null;

            var positionRow = BuildPositionRow(ip, out var position, out var elapsed, out var total);
            volume = CreateVolumeControls(ip);
            var volumeRow = BarVolume(volume, $"Volume of {DeviceName(ip)}");
            var buttons = new StackPanel { Children = { shuffle, previous, playPause, next, repeat, queue } };
            var panel = new StackPanel { Children = { buttons } };
            buttons.Orientation = Orientation.Horizontal;
            buttons.Spacing = 6;

            var art = new ArtworkView();
            if (coverOpensBigPlayer) HookCoverOpen(art, ip);
            var title = new ScrollingText { FontWeight = FontWeight.SemiBold };
            var artist = new ScrollingText { Classes = { "muted", "small" } }.HideWhenEmpty();
            var detail = new TextBlock();
            var playing = new PlayingIndicator { Foreground = Palette.AccentText };
            controls = new NowPlayingControls(art, title, artist, detail, playing, playPause, playPauseIcon, previous, next,
                shuffle, shuffleIcon, repeat, repeatIcon, positionRow, position, elapsed, total);
            buttons.IsEnabled = volumeRow.IsEnabled = !_owner.IsDeviceLocked(ip);
            return PlayerBarLayout(art, title, LineWithQuality(artist, detail, playing), panel, positionRow, volumeRow);
        }

        private void ApplyLibraryPlayer(string ip)
        {
            if (ip != _libraryPlayerIp || _libraryPlayerControls == null) return;
            ApplyNowPlayingTo(ip, _libraryPlayerControls);
        }

        private void AdvanceLibraryPlayer(string ip, int positionMs)
        {
            if (ip == _libraryPlayerIp && _libraryPlayerControls != null) ShowPosition(_libraryPlayerControls, positionMs);
        }
    }
}
