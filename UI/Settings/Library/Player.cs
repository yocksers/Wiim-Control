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
        private const double BarButtonSpacing = 6;
        private const double BarButtonsWidth = 6 * LibraryPlayButtonSize + 5 * BarButtonSpacing;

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
            row.Margin = default;
            row.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(row, tip);
            return row;
        }


        private static StackPanel LineWithQuality(Control artist, TextBlock detail, Control? playing)
        {
            detail.Classes.Set("dim", true);
            detail.Classes.Set("small", true);
            detail.TextTrimming = TextTrimming.CharacterEllipsis;
            detail.VerticalAlignment = VerticalAlignment.Center;
            var quality = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
            if (playing != null)
            {
                playing.VerticalAlignment = VerticalAlignment.Center;
                playing.Margin = new Thickness(0, 0, 6, 0);
                DockPanel.SetDock(playing, Dock.Left);
                quality.Children.Add(playing);
            }
            quality.Children.Add(detail);
            return new StackPanel { Children = { artist, quality } };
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

        private void HookPlayerBar(Control page, Grid host, ComboBox picker, Func<bool>? onComputer = null)
        {
            _playerPages.Add(page);
            picker.SelectionChanged += (_, _) =>
            {
                if (!page.IsVisible) return;
                bool local = onComputer?.Invoke() == true;
                if (!local && _libraryPlayerKey == LocalPlayerKey && AmpOf(picker) is { } ip && _owner.LocalPlayerActive)
                    _ = _owner.MoveLocalPlaybackAsync(TargetOf(ip));
                ShowLibraryPlayer(AmpOf(picker), local);
            };
            page.PropertyChanged += (_, e) =>
            {
                if (e.Property != IsVisibleProperty || !page.IsVisible) return;
                HostLibraryPlayer(host, 1);
                ShowLibraryPlayer(AmpOf(picker), onComputer?.Invoke() == true);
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
            if (_localControls?.Bar.Art is { } oldArt)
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
            var bar = new PlayerBar(_owner, seconds => SeekAsync(ip, seconds));
            bar.Shuffle.IsVisible = bar.Repeat.IsVisible = false;
            bar.Shuffle.Click += async (_, _) => await ToggleShuffleAsync(ip);
            bar.Repeat.Click += async (_, _) => await CycleRepeatAsync(ip);
            bar.Previous.Click += async (_, _) => await TransportAsync(ip, "prev");
            bar.PlayPause.Click += async (_, _) => await TransportAsync(ip, "onepause");
            bar.Next.Click += async (_, _) => await TransportAsync(ip, "next");
            bar.Queue.Click += (_, _) => openQueue();
            bar.Queue.IsVisible = _queuePage != null;
            volume = CreateVolumeControls(ip);
            var volumeRow = BarVolume(volume, $"Volume of {DeviceName(ip)}");
            bar.Volumes.Children.Add(volumeRow);
            if (coverOpensBigPlayer) HookCoverOpen(bar.Art, ip);
            controls = bar.AsNowPlaying();
            bar.Device = DeviceName(TargetOf(ip));
            bar.Buttons.IsEnabled = volumeRow.IsEnabled = !_owner.IsDeviceLocked(ip);
            return bar.Root;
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
