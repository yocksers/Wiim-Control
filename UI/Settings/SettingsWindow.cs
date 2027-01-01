using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow : Window
    {
        private readonly WiimController _owner;
        private double _scale;
        private readonly ScaledContent _scaler;
        private Size _normalSize;
        private PixelPoint? _normalPosition;
        private const int VisibleTitle = 48;

        private readonly TextBlock _lblDeviceName = new() { Classes = { "device" }, Margin = new Thickness(4, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _lblDeviceIp = new() { Classes = { "muted" }, Margin = new Thickness(4, 2, 4, 0) };
        private readonly List<(Button Item, Border Bar, Control Page, string? Section)> _pages = [];
        private readonly Dictionary<Control, TextBlock> _pageTitles = new();
        private readonly Dictionary<Control, Action<string>> _sectionHandlers = new();
        private readonly Panel _content = new();
        private Control? _devicesPage;
        private Border? _sidebar;
        private Button? _homeTheaterNav;
        private Button? _showMenuButton;
        private event Action? Reloaded;
        private readonly PresetsPage _presets;
        private readonly AmpPage _amp;
        private readonly EqPage _eq;
        private readonly LibraryPage _library;

        private readonly TextBlock _lblDeviceCount = Subtitle();
        private readonly StackPanel _deviceList = new();

        private const double FieldWidth = 260;
        private const double DevicePickerWidth = 240;
        private const double WideFieldWidth = 360;
        private const double FieldGap = 8;
        private bool _loading;

        private string? _comboActive;
        private bool _followActive;
        private string? _openFor;
        private readonly List<(Control Page, Func<Task> Refresh)> _devicePages = [];
        private readonly Dictionary<string, TextBlock> _inputLabels = new();
        private bool _closeFlushing;
        private bool _closeFlushed;

        private readonly TextBlock _lblGroupStatus = Subtitle();
        private readonly StackPanel _groupList = new();
        private MultiroomSnapshot? _multiroom;
        private List<SavedGroup> _savedGroups = [];
        private bool _groupBusy;

        private readonly Dictionary<string, DeviceVolume> _volumes = new();
        private readonly Dictionary<string, VolumeControls> _volumeControls = new();
        private readonly Dictionary<string, int> _pendingVolumes = new();
        private readonly Dictionary<string, DateTime> _volumeTouched = new();
        private readonly HashSet<string> _volumeSending = new();
        private readonly DispatcherTimer _volumeSendTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
        private readonly DispatcherTimer _volumePollTimer = new() { Interval = TimeSpan.FromSeconds(1) };
        private bool _volumeUpdating;
        private bool _volumePolling;

        private readonly Dictionary<string, DeviceStatus> _statuses = new();
        private readonly Dictionary<string, NowPlayingControls> _nowPlayingControls = new();
        private readonly ComboBox _cboAmp = new FitComboBox();
        private readonly StackPanel _ampList = new();
        private readonly TextBlock _lblAmpStatus = Subtitle();
        private readonly SemaphoreSlim _ampGate = new(1, 1);
        private bool _volumeOnlyPolling;
        private int _pollTick;
        private const int InstantPollTicks = 15;

        private sealed record VolumeControls(LevelSlider Slider, TextBlock Value, Button Mute, PathIcon MuteIcon);

        private sealed record NowPlayingControls(ArtworkView Art, TextBlock Title, TextBlock Artist, TextBlock Detail,
            PlayingIndicator Playing, Button PlayPause, PathIcon PlayPauseIcon, Button Previous, Button Next,
            Button Shuffle, PathIcon ShuffleIcon, Button Repeat, PathIcon RepeatIcon,
            Grid PositionRow, LevelSlider Position, TextBlock Elapsed, TextBlock Total);

        public SettingsWindow(WiimController owner)
        {
            _owner = owner;
            _scale = owner.UiScale;
            SetUpTaskbar();
            Title = "Wiim Control";
            Icon = new WindowIcon(AssetLoader.Open(new Uri(
                $"avares://WiimControl/Assets/{(OperatingSystem.IsWindows() ? "logo.ico" : "tray.png")}")));
            WindowChrome.Apply(this);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            MinWidth = 960 * _scale;
            MinHeight = 640 * _scale;
            var size = owner._windowSize ?? new Size(1120 * _scale, 820 * _scale);
            Width = Math.Max(size.Width, MinWidth);
            Height = Math.Max(size.Height, MinHeight);
            _normalSize = new Size(Width, Height);

            _presets = new PresetsPage(this);
            _amp = new AmpPage(this);
            _eq = new EqPage(this);
            _library = new LibraryPage(this);
            HookLocalPlayer();
            _scaler = new ScaledContent { Scale = _scale, Child = BuildLayout() };
            Content = _scaler;
            LoadFromOwner();
            HookIdleBigPlayer();
            HookMouseBack();
            Opened += (_, _) =>
            {
                if (!_owner._startFullScreen) return;
                SetAppFullScreen(true);
                Activate();
            };

            KeyDown += (_, e) =>
            {
                if (e.Key == Key.F11 && _npIp != null && _npWindow == null) SetNowPlayingFullScreen(_npRestoreState == null);
                else if (e.Key == Key.F11 && _npIp == null) SetAppFullScreen(_appRestoreState == null);
                if (e.Key != Key.Escape) return;
                if (_npIp != null && CloseNowPlayingSettings()) return;
                if (_npWindow != null)
                {
                    Hide();
                    return;
                }
                if (_npRestoreState != null) SetNowPlayingFullScreen(false);
                else if (_npIp != null) HideNowPlayingView();
                else if (_appRestoreState != null) SetAppFullScreen(false);
                else Close();
            };
            _volumeSendTimer.Tick += (_, _) => FlushVolumes();
            _positionTimer.Tick += (_, _) => AdvancePositions();
            _volumePollTimer.Tick += async (_, _) =>
            {
                if (!PlayerWindowShowing && (_devicesPage is not { IsVisible: true } && _libraryPage is not { IsVisible: true } && _tidalPage is not { IsVisible: true } && _deezerPage is not { IsVisible: true } && _spotifyPage is not { IsVisible: true } && !_playerPages.Any(p => p.IsVisible) || WindowState == WindowState.Minimized)) return;
                bool instant = _owner._knownDevices.Count > 0 && _owner.OtherDevices.Count == 0 && _owner._knownDevices.All(d => _owner.HasInstantUpdates(d.Ip));
                if (instant)
                {
                    if (++_pollTick % InstantPollTicks == 0) await RefreshDeviceStatusesAsync();
                    return;
                }
                if (++_pollTick % 3 == 0) await RefreshDeviceStatusesAsync();
                else await RefreshVolumesAsync();
            };
            SizeChanged += (_, _) => { if (WindowState == WindowState.Normal) _normalSize = new Size(Width, Height); };
            PositionChanged += (_, _) => { if (WindowState == WindowState.Normal && IsVisible) _normalPosition = Position; };
            RestorePosition(owner._windowPosition);
            FitToScreen(center: false);
            if (owner._windowMaximized) WindowState = WindowState.Maximized;
            Opened += async (_, _) =>
            {
                _owner.UpdateNowPlayingInterval();
                _volumePollTimer.Start();
                _positionTimer.Start();
                await Task.WhenAll(RefreshMultiroomAsync(), RefreshDeviceStatusesAsync(), _amp.RefreshAmpAsync(), _presets.RefreshPresetsAsync());
            };
            Closing += async (_, e) =>
            {
                if (_closeFlushed) return;
                if (_npWindow != null && e.CloseReason == WindowCloseReason.WindowClosing && !e.IsProgrammatic)
                {
                    e.Cancel = true;
                    Hide();
                    return;
                }
                if (_npIp != null && e.CloseReason == WindowCloseReason.WindowClosing && !e.IsProgrammatic)
                {
                    e.Cancel = true;
                    HideNowPlayingView();
                    return;
                }
                e.Cancel = true;
                if (_closeFlushing) return;
                _closeFlushing = true;
                var savedState = _npWindow == null ? _npRestoreState ?? WindowState : WindowState;
                if (savedState == WindowState.FullScreen && _appRestoreState is { } beforeFullScreen) savedState = beforeFullScreen;
                _owner.SaveWindowState(_normalSize, savedState == WindowState.Maximized, _normalPosition);
                var flush = FlushBeforeCloseAsync();
                await Task.WhenAny(flush, Task.Delay(TimeSpan.FromSeconds(3)));
                _closeFlushed = true;
                Close();
            };
            _owner.TimeDisplayChanged += OnTimeDisplayChanged;
            Closed += (_, _) =>
            {
                _owner.TimeDisplayChanged -= OnTimeDisplayChanged;
                CloseNowPlayingWindow();
                _volumeSendTimer.Stop();
                _volumePollTimer.Stop();
                _positionTimer.Stop();
            };
        }

        private void ApplyScale(int percent)
        {
            double scale = percent / 100.0, ratio = scale / _scale;
            _scale = scale;
            _scaler.Scale = scale;
            if (_npWindowScaler != null) _npWindowScaler.Scale = scale;
            foreach (var popup in new Flyout?[] { _npLyricsDelayFlyout, _barVolumeFlyout })
                if (popup?.Content is ScaledContent scaled) scaled.Scale = scale;
            UpdateMinimumWidth();
            MinHeight = 640 * scale;
            if (WindowState != WindowState.Normal) return;
            Width = Math.Max(Width * ratio, MinWidth);
            Height = Math.Max(Height * ratio, MinHeight);
            FitToScreen();
        }

        private void RestorePosition(PixelPoint? saved)
        {
            if (saved is not { } at) return;
            var screen = Screens.All.FirstOrDefault(s => s.WorkingArea.Intersects(new PixelRect(at.X, at.Y, VisibleTitle * 4, VisibleTitle)));
            if (screen == null) return;
            var area = screen.WorkingArea;
            int width = (int)Math.Min(Width * screen.Scaling, area.Width), height = (int)Math.Min(Height * screen.Scaling, area.Height);
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(Math.Clamp(at.X, area.X, area.Right - width), Math.Clamp(at.Y, area.Y, area.Bottom - height));
            _normalPosition = Position;
        }

        private void FitToScreen(bool center = true)
        {
            var screen = (center ? Screens.ScreenFromVisual(this) : Screens.ScreenFromPoint(Position)) ?? Screens.Primary;
            if (screen == null) return;
            double scaling = screen.Scaling;
            double maxWidth = screen.WorkingArea.Width / scaling, maxHeight = screen.WorkingArea.Height / scaling;
            MinWidth = Math.Min(MinWidth, maxWidth);
            MinHeight = Math.Min(MinHeight, maxHeight);
            Width = Math.Min(Width, maxWidth);
            Height = Math.Min(Height, maxHeight);
            if (!center) return;
            Position = new PixelPoint(
                screen.WorkingArea.X + (int)((maxWidth - Width) * scaling / 2),
                screen.WorkingArea.Y + (int)((maxHeight - Height) * scaling / 2));
        }

        private static TextBlock Subtitle() => new()
        {
            Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14, 0, 0, 6)
        };

        private static Button Pill(string text, bool accent = false)
        {
            var button = new Button { Content = text };
            button.Classes.Add("pill");
            if (accent) button.Classes.Add("accent");
            return button;
        }

        internal static (Button Button, PathIcon Icon) IconButton(StreamGeometry geometry)
        {
            var icon = new PathIcon { Data = geometry, Width = 20, Height = 20 };
            var button = new Button { Content = icon };
            button.Classes.Add("icon");
            return (button, icon);
        }

        private static Button PlusPill(string text)
        {
            var button = Pill(string.Empty);
            button.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children =
                {
                    new PathIcon { Data = Icons.Plus, Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }
                }
            };
            button.VerticalAlignment = VerticalAlignment.Center;
            return button;
        }

        private static void MakeSearchBox(TextBox box, Func<Task> search)
        {
            var (button, icon) = IconButton(Icons.Search);
            button.Width = button.Height = 28;
            button.Padding = new Thickness(4);
            button.Margin = new Thickness(5, 0, 0, 0);
            icon.Foreground = Palette.TextMuted;
            ToolTip.SetTip(button, "Search");
            button.Click += async (_, _) => await search();
            box.InnerLeftContent = button;
            box.KeyDown += async (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                await search();
            };
        }

        private static TextBlock Muted(string text) => new()
        {
            Text = text, Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6)
        };

        private static TextBlock Info(string text) => new()
        {
            Text = text, Classes = { "muted" }, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center
        };

        private static ComboBoxItem ComboItem(object tag, string text) => new() { Content = text, Tag = tag };

        private static ComboBox ChoiceCombo(IEnumerable<ComboBoxItem> items)
        {
            var combo = new FitComboBox();
            foreach (var item in items) combo.Items.Add(item);
            return combo;
        }

        private static Grid LabeledRow(string text, Control field)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 4) };
            row.Children.Add(new TextBlock
            {
                Text = text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 16, 0)
            });
            Grid.SetColumn(field, 1);
            field.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(field);
            DescribeField(row, field);
            return row;
        }

        private static Grid ToggleRow(string text, ToggleSwitch toggle)
        {
            var label = new TextBlock
            {
                Text = text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 16, 0), Cursor = new Cursor(StandardCursorType.Hand)
            };
            label.PointerPressed += (_, _) => { if (toggle.IsEffectivelyEnabled) toggle.IsChecked = toggle.IsChecked != true; };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 2) };
            row.Children.Add(label);
            Grid.SetColumn(toggle, 1);
            row.Children.Add(toggle);
            DescribeField(row, toggle);
            return row;
        }

        private static Border Card(string? heading, params Control[] rows)
        {
            var stack = new StackPanel();
            string[] about = [.. rows.OfType<About>().Select(a => a.Text)];
            if (heading != null)
            {
                var title = new TextBlock { Text = heading, Classes = { "heading" }, Margin = new Thickness(0, 0, 0, 10) };
                stack.Children.Add(about.Length > 0 ? WithInfo(title, about) : title);
            }
            foreach (var r in rows.Where(r => r is not About)) stack.Children.Add(r);
            var card = new Border { Child = stack };
            card.Classes.Add("card");
            return card;
        }

        private static void SetRows(Panel list, IEnumerable<Control> rows)
        {
            list.Children.Clear();
            foreach (var r in rows) list.Children.Add(r);
        }

        private const double HeaderButtonGap = 16, HeaderSearchGap = 24, HeaderSearchWidth = 330, HeaderSearchMinWidth = 190;

        private Control Page(string title, TextBlock? subtitle, Control[] actions, Control body, bool scroll = true, bool subtitleBelow = false,
            Control[]? secondRow = null, TextBox? search = null, string? about = null)
        {
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            var titleText = new TextBlock { Text = title, Classes = { "title" } };
            titleRow.Children.Add(titleText);
            if (about != null) titleRow.Children.Add(new InfoIcon(about));
            if (subtitle != null && !subtitleBelow) titleRow.Children.Add(subtitle);
            if (search != null)
            {
                search.Width = HeaderSearchWidth;
                search.Margin = new Thickness(HeaderSearchGap, 0, 0, 0);
                search.VerticalAlignment = VerticalAlignment.Center;
                titleRow.Children.Add(search);
            }

            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), Margin = new Thickness(0, 0, 0, 18) };
            header.Children.Add(titleRow);
            if (subtitle != null && subtitleBelow)
            {
                subtitle.Margin = new Thickness(0, 4, 0, 0);
                subtitle.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
                Grid.SetRow(subtitle, 1);
                if (secondRow == null) Grid.SetColumnSpan(subtitle, 2);
                else subtitle.VerticalAlignment = VerticalAlignment.Center;
                header.Children.Add(subtitle);
            }
            if (secondRow != null)
            {
                var row = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0)
                };
                foreach (var control in secondRow) row.Children.Add(control);
                Grid.SetRow(row, 1);
                Grid.SetColumn(row, 1);
                header.Children.Add(row);
            }
            if (actions.Length > 0)
            {
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
                foreach (var a in actions) buttons.Children.Add(a);
                Grid.SetColumn(buttons, 1);
                header.Children.Add(buttons);
                if (header.RowDefinitions.Count == 2) header.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                bool? wrapped = null;
                void FitButtons()
                {
                    double titleWidth = titleRow.Children.Sum(c => c.DesiredSize.Width), used = buttons.DesiredSize.Width + HeaderButtonGap;
                    if (search != null)
                    {
                        titleWidth -= search.DesiredSize.Width;
                        double room = header.Bounds.Width - titleWidth - HeaderSearchGap;
                        if (room - used >= HeaderSearchMinWidth) room -= used;
                        search.Width = Math.Clamp(room, HeaderSearchMinWidth, HeaderSearchWidth);
                        if (search.IsVisible) titleWidth += HeaderSearchGap + HeaderSearchMinWidth;
                    }
                    bool wrap = titleWidth + used > header.Bounds.Width;
                    if (wrap == wrapped) return;
                    wrapped = wrap;
                    Grid.SetRow(buttons, wrap ? 2 : 0);
                    Grid.SetColumn(buttons, wrap ? 0 : 1);
                    Grid.SetColumnSpan(buttons, wrap ? 2 : 1);
                    buttons.Margin = wrap ? new Thickness(0, 12, 0, 0) : new Thickness(0);
                }
                header.SizeChanged += (_, _) => FitButtons();
                buttons.SizeChanged += (_, _) => FitButtons();
                titleRow.SizeChanged += (_, _) => FitButtons();
                if (search != null)
                    search.PropertyChanged += (_, e) =>
                    {
                        if (e.Property == IsVisibleProperty) FitButtons();
                    };
            }

            var page = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(30, 20, 30, 16) };
            page.Children.Add(header);
            if (scroll) body.Margin = new Thickness(body.Margin.Left, body.Margin.Top, body.Margin.Right + 12, body.Margin.Bottom);
            Control content = scroll ? new ScrollViewer { Content = body } : body;
            Grid.SetRow(content, 1);
            page.Children.Add(content);
            _pageTitles[page] = titleText;
            return page;
        }

        private Control BuildLayout()
        {
            var devicesPage = BuildDevicesPage();
            _devicesPage = devicesPage;
            var multiroomPage = new LazyPage(BuildMultiroomPage);
            Reloaded += _presets.LoadPresetAmps;
            var presetsPage = new LazyPage(_presets.Build);
            Reloaded += _library.FillDevices;
            var libraryPage = new LazyPage(_library.Build);
            _libraryPage = libraryPage;
            var foldersPage = new LazyPage(new FoldersPage(this).Build);
            var spotify = new SpotifyPage(this);
            Reloaded += spotify.FillDevices;
            var spotifyPage = new LazyPage(spotify.Build);
            _spotifyPage = spotifyPage;
            _spotifyNav = Nav("Spotify", Icons.Spotify, spotifyPage);
            _spotifyNav.IsVisible = _owner.SpotifyEnabled;
            var tidal = new TidalPage(this);
            Reloaded += tidal.FillDevices;
            var tidalPage = new LazyPage(tidal.Build);
            _tidalPage = tidalPage;
            _tidalNav = Nav("TIDAL", Icons.Tidal, tidalPage);
            _tidalNav.IsVisible = _owner.TidalEnabled;
            var deezer = new DeezerPage(this);
            Reloaded += deezer.FillDevices;
            var deezerPage = new LazyPage(deezer.Build);
            _deezerPage = deezerPage;
            _deezerNav = Nav("Deezer", Icons.Deezer, deezerPage);
            _deezerNav.IsVisible = _owner.DeezerEnabled;
            var radio = new RadioPage(this);
            Reloaded += radio.FillDevices;
            var radioPage = new LazyPage(radio.Build);
            var radioNav = Nav("Radio", Icons.Radio, radioPage);
            var plex = new MusicServerPage(this, new PlexSource(this), () => { });
            Reloaded += plex.FillDevices;
            var plexPage = new LazyPage(plex.Build);
            _plexPage = plexPage;
            _plexNav = Nav("Plex", Icons.Plex, plexPage);
            _plexNav.IsVisible = _owner.PlexEnabled;
            Button? embyNav = null;
            var embySource = new EmbySource(this);
            var emby = new MusicServerPage(this, embySource, () => SetNavText(embyNav, embySource.Title));
            Reloaded += emby.FillDevices;
            var embyPage = new LazyPage(emby.Build);
            _embyPage = embyPage;
            embyNav = _embyNav = Nav(embySource.Title, Icons.MediaServerIcon, embyPage);
            _embyNav.IsVisible = _owner.EmbyMusicEnabled;
            var recent = new RecentPage(this);
            Reloaded += recent.FillDevices;
            var recentPage = new LazyPage(recent.Build);
            var streaming = new StreamingServicesPage(this);
            Reloaded += streaming.FillDevices;
            var streamingPage = new LazyPage(streaming.Build);
            var queue = new QueuePage(this);
            Reloaded += queue.FillDevices;
            var queuePage = new LazyPage(queue.Build);
            _queuePage = queuePage;
            Reloaded += _eq.FillEqAmpCombo;
            var eqPage = new LazyPage(_eq.Build, () => _ = _eq.RefreshEqAsync());
            _eqPageRef = eqPage;
            eqPage.PropertyChanged += (_, e) =>
            {
                if (e.Property == IsVisibleProperty && eqPage.IsVisible && eqPage.Child != null) _ = _eq.RefreshEqAsync();
            };
            Reloaded += _eq.FillRoomFitAmpCombo;
            var roomFitPage = new LazyPage(_eq.BuildRoomFit, () => _ = _eq.RefreshRoomFitAsync());
            _roomFitPageRef = roomFitPage;
            var mediaKeys = new MediaKeysPage(this);
            Reloaded += mediaKeys.Load;
            var mediaKeysPage = new LazyPage(mediaKeys.Build);
            var themesPage = new LazyPage(new ThemesPage(this).Build);
            var documentationPage = new LazyPage(BuildDocumentationPage);
            var output = new OutputPage(this);
            Reloaded += output.FillDevices;
            var outputPage = new LazyPage(output.Build);
            _outputPageRef = outputPage;
            _outputView = output;
            var inputs = new InputsPage(this);
            Reloaded += inputs.FillDevices;
            var inputsPage = new LazyPage(inputs.Build);
            var subwoofer = new SubwooferPage(this);
            Reloaded += subwoofer.FillDevices;
            var subwooferPage = new LazyPage(subwoofer.Build);
            var barHomeTheater = new BarHomeTheaterPage(this);
            Reloaded += barHomeTheater.FillDevices;
            var homeTheaterPage = new LazyPage(barHomeTheater.Build);
            _homeTheaterPage = homeTheaterPage;
            _barHomeTheater = barHomeTheater;
            _homeTheaterNav = Nav("Home Theater", Icons.HomeTheater, homeTheaterPage);
            var audioSettings = new AudioSettingsPage(this);
            Reloaded += audioSettings.FillDevices;
            var audioSettingsPage = new LazyPage(audioSettings.Build);
            var loudness = new LoudnessPage(this);
            var loudnessPage = new LazyPage(loudness.Build);
            Reloaded += _amp.FillDevices;
            var ampPage = new LazyPage(_amp.Build);
            _ampPageRef = ampPage;
            var sleepPage = new LazyPage(new SleepPage(this).Build);
            var generalSettings = new GeneralPage(this);
            _generalView = generalSettings;
            Reloaded += generalSettings.Load;
            var generalPage = new LazyPage(generalSettings.Build);
            var updatesPage = new LazyPage(new UpdatesPage(this).Build);
            _devicePages.AddRange([
                (presetsPage, _presets.RefreshPresetsAsync), (audioSettingsPage, audioSettings.RefreshAudioSettingsAsync), (outputPage, () => output.RefreshOutputAsync()),
                (inputsPage, () => inputs.RefreshInputsAsync()), (subwooferPage, () => subwoofer.RefreshSubwooferAsync()),
                (roomFitPage, () => _eq.RefreshRoomFitAsync())
            ]);
            _deviceSettings.AddRange([
                new(GroupSound, SettingEqualizer, Icons.Equalizer, eqPage, EqualizerTextAsync, "Not available", _eq.FillEqAmpCombo, () => _eq.EqIp),
                new(GroupSound, "RoomFit", Icons.Room, roomFitPage, RoomFitTextAsync, "Not set up", _eq.FillRoomFitAmpCombo, () => _eq.RoomFitIp,
                    Refresh: () => _ = _eq.RefreshRoomFitAsync()),
                new(GroupSound, SettingDynamicEq, Icons.Volume, loudnessPage, DynamicEqTextAsync, "Off", Picked: () => loudness.Ip),
                new(GroupSound, "Audio settings", Icons.AudioSettings, audioSettingsPage, Fixed("Volume limit, balance and more"), "Not available",
                    audioSettings.FillDevices, () => audioSettings.Ip),
                new(GroupConnections, "Inputs", Icons.Input, inputsPage, InputTextAsync, "Names and shown inputs", inputs.FillDevices, () => inputs.Ip),
                new(GroupConnections, "Output", Icons.Output, outputPage, OutputTextAsync, "Not available", output.FillDevices, () => output.Ip),
                new(GroupConnections, SubwooferPage.SectionSubOut, Icons.Speaker, subwooferPage, SubOutTextAsync, "Not available", subwoofer.FillDevices, () => subwoofer.Ip,
                    SubwooferPage.SectionSubOut, ip => _owner.SubwooferSupport(ip) != false),
                new(GroupConnections, SubwooferPage.SectionHighPass, Icons.HighPass, subwooferPage, HighPassTextAsync, "Not available", subwoofer.FillDevices, () => subwoofer.Ip,
                    SubwooferPage.SectionHighPass, ip => _owner.HighPassSupport(ip) != false),
                new(GroupConnections, AmpPage.SectionNetwork, Icons.Wifi, ampPage, NetworkTextAsync, "Not available", _amp.FillDevices, () => _amp.Ip, AmpPage.SectionNetwork),
                new(GroupTimers, AmpPage.SectionAlarms, Icons.Alarm, ampPage, AlarmsTextAsync, "Not available", _amp.FillDevices, () => _amp.Ip, AmpPage.SectionAlarms),
                new(GroupTimers, SettingSleepTimer, Icons.Sleep, sleepPage, SleepTextAsync, "Off"),
                new(GroupDevice, AmpPage.SectionHardware, Icons.Wrench, ampPage, Fixed("Lights and buttons"), "Not available", _amp.FillDevices, () => _amp.Ip,
                    AmpPage.SectionHardware),
                new(GroupDevice, AmpPage.SectionDisplay, Icons.Display, ampPage, Fixed("Brightness and clock"), "Not available", _amp.FillDevices, () => _amp.Ip,
                    AmpPage.SectionDisplay, ip => _owner.HasScreen(ip)),
                new(GroupDevice, AmpPage.SectionRemote, Icons.Remote, ampPage, RemoteTextAsync, "Volume steps", _amp.FillDevices, () => _amp.Ip, AmpPage.SectionRemote),
                new(GroupDevice, AmpPage.SectionStandby, Icons.Power, ampPage, StandbyTextAsync, "Not available", _amp.FillDevices, () => _amp.Ip, AmpPage.SectionStandby),
                new(GroupDevice, AmpPage.SectionDeviceInfo, Icons.Info, ampPage, DeviceInfoTextAsync, "Not available", _amp.FillDevices, () => _amp.Ip,
                    AmpPage.SectionDeviceInfo)
            ]);
            AddDeviceSettingsPage();

            var hideMenu = MenuButton(Icons.HideMenu, "Hide the menu", hidden: true);
            hideMenu.Margin = new Thickness(0, 0, 14, 0);
            hideMenu.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(hideMenu, Dock.Right);
            var gear = SettingsGear();
            DockPanel.SetDock(gear, Dock.Right);
            var header = new DockPanel { Children = { hideMenu, gear, new StackPanel { Children = { _lblDeviceName, _lblDeviceIp } } } };
            DockPanel.SetDock(header, Dock.Top);
            var sidebarItems = new StackPanel();
            sidebarItems.Children.Add(NavSection("Devices", NavGroup(Nav("Devices", Icons.Speaker, devicesPage), Nav("Multiroom", Icons.Link, multiroomPage),
                _homeTheaterNav, Nav("Presets", Icons.Star, presetsPage))));
            sidebarItems.Children.Add(NavSection("Library", NavGroup(
                Nav("Browse", Icons.Library, libraryPage), Nav("Queue", Icons.Queue, queuePage), Nav("Recent", Icons.History, recentPage),
                Nav("Folders", Icons.Folder, foldersPage))));
            sidebarItems.Children.Add(NavSection("Music Services", NavGroup(
                _spotifyNav, _tidalNav, _deezerNav, _plexNav, _embyNav, radioNav, Nav("Services", Icons.Cast, streamingPage))));
            sidebarItems.Children.Add(NavSection("Wiim Control", NavGroup(
                Nav("Media keys", Icons.Keyboard, mediaKeysPage), Nav("General", Icons.Settings, generalPage), Nav("Updates", Icons.Update, updatesPage),
                Nav("Themes", Icons.Palette, themesPage), Nav("Documentation", Icons.Info, documentationPage))));

            _pageBacks[libraryPage] = _library.StepBack;
            _pageBacks[spotifyPage] = spotify.StepBack;
            _pageBacks[tidalPage] = tidal.StepBack;
            _pageBacks[deezerPage] = deezer.StepBack;
            _pageBacks[plexPage] = plex.StepBack;
            _pageBacks[embyPage] = emby.StepBack;
            var menuScroll = MenuScroller(sidebarItems);
            var (toTop, toTopIcon) = IconButton(Icons.ToTop);
            toTopIcon.Width = toTopIcon.Height = 18;
            toTop.Width = toTop.Height = 32;
            toTop.Padding = new Thickness(0);
            toTop.MinHeight = 0;
            toTop.Margin = new Thickness(0, 0, 14, 0);
            toTop.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(toTop, "Scroll the menu to the top");
            toTop.Click += (_, _) => menuScroll.ScrollToHome();
            DockPanel.SetDock(toTop, Dock.Right);
            var coffee = new DockPanel
            {
                Margin = new Thickness(4, 12, 0, 0),
                Children =
                {
                    toTop,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { CoffeeButton(), WiimButton() } }
                }
            };
            DockPanel.SetDock(coffee, Dock.Bottom);
            var sidebar = new Border
            {
                Background = Palette.Sidebar, Width = 250, Padding = new Thickness(12, 16),
                Child = new DockPanel { Children = { header, coffee, menuScroll } }
            };

            _showMenuButton = MenuButton(Icons.Menu, "Show the menu", hidden: false);
            _showMenuButton.HorizontalAlignment = HorizontalAlignment.Left;
            _showMenuButton.VerticalAlignment = VerticalAlignment.Top;
            _showMenuButton.Margin = new Thickness(10, 22, 0, 0);
            var root = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,*") };
            Grid.SetRowSpan(sidebar, 2);
            root.Children.Add(sidebar);
            Grid.SetColumn(_content, 1);
            Grid.SetRow(_content, 1);
            root.Children.Add(_content);
            Grid.SetColumn(_showMenuButton, 1);
            Grid.SetRow(_showMenuButton, 1);
            root.Children.Add(_showMenuButton);
            var strip = BuildTitleStrip();
            Grid.SetColumnSpan(strip, 2);
            root.Children.Add(strip);
            ShowPage(devicesPage);
            _sidebar = sidebar;
            ApplySidebarVisibility();
            _appResizeGrips = BuildResizeGrips(this, () => WindowState != WindowState.Normal);
            var layout = new Panel { Children = { root, BuildNowPlayingOverlay(), _appResizeGrips } };
            _mainRoot = root;
            _npOverlay.PropertyChanged += (_, e) =>
            {
                if (e.Property == IsVisibleProperty) HideMainBehindBigPlayer();
            };
            _npOverlay.AttachedToVisualTree += (_, _) => HideMainBehindBigPlayer();
            _npOverlay.DetachedFromVisualTree += (_, _) => HideMainBehindBigPlayer();
            ApplyBorderless();
            return layout;
        }

        private Grid? _mainRoot;

        private void HideMainBehindBigPlayer()
        {
            UpdateScreenAwake();
            if (_mainRoot == null) return;
            bool covered = _npOverlay.IsVisible && ReferenceEquals(TopLevel.GetTopLevel(_npOverlay), this);
            if (_mainRoot.IsVisible == covered) _mainRoot.IsVisible = !covered;
        }

        private const double MenuScrollBarRoom = 9;

        private static ScrollViewer MenuScroller(Control items)
        {
            items.Margin = new Thickness(0, 0, MenuScrollBarRoom, 0);
            return new ScrollViewer { Content = items, AllowAutoHide = false, Classes = { "menu" } };
        }

        private Button MenuButton(StreamGeometry icon, string tip, bool hidden)
        {
            var (button, path) = IconButton(icon);
            path.Width = path.Height = 18;
            button.Width = button.Height = 32;
            button.Padding = new Thickness(0);
            button.MinHeight = 0;
            ToolTip.SetTip(button, tip);
            button.Click += (_, _) =>
            {
                _owner.SetSidebarHidden(hidden);
                ApplySidebarVisibility();
            };
            return button;
        }

        private void ApplySidebarVisibility()
        {
            bool hidden = _owner._sidebarHidden;
            if (_sidebar != null) _sidebar.IsVisible = !hidden;
            if (_showMenuButton != null) _showMenuButton.IsVisible = hidden;
            _content.Margin = new Thickness(hidden ? 34 : 0, 0, 0, 0);
            UpdateMinimumWidth();
        }

        private static Border NavGroup(params Button?[] buttons)
        {
            var items = buttons.OfType<Button>().ToArray();
            var list = new StackPanel();
            var separators = new Border[items.Length];
            void Update()
            {
                bool before = false;
                for (int i = 0; i < items.Length; i++)
                {
                    separators[i].IsVisible = before && items[i].IsVisible;
                    before |= items[i].IsVisible;
                }
            }
            for (int i = 0; i < items.Length; i++)
            {
                separators[i] = new Border { Classes = { "navseparator" } };
                if (i > 0) list.Children.Add(separators[i]);
                list.Children.Add(items[i]);
                items[i].PropertyChanged += (_, e) =>
                {
                    if (e.Property == IsVisibleProperty) Update();
                };
            }
            Update();
            return new Border { Classes = { "navgroup" }, Child = list };
        }

        private StackPanel NavSection(string name, Border group)
        {
            var chevron = new PathIcon { Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(chevron, Dock.Right);
            var header = new Button
            {
                Classes = { "section" }, Margin = new Thickness(4, 22, 16, 6),
                Content = new DockPanel
                {
                    Children = { chevron, new TextBlock { Text = name, Classes = { "small", "muted" }, VerticalAlignment = VerticalAlignment.Center } }
                }
            };
            void Apply(bool collapsed)
            {
                group.IsVisible = !collapsed;
                chevron.Data = collapsed ? Icons.ChevronRight : Icons.ChevronDown;
            }
            Apply(_owner.IsSectionCollapsed(name));
            header.Click += (_, _) =>
            {
                bool collapse = group.IsVisible;
                _owner.SetSectionCollapsed(name, collapse);
                Apply(collapse);
            };
            return new StackPanel { Children = { header, group } };
        }

        private Button Nav(string text, StreamGeometry icon, Control page, string? section = null)
        {
            var bar = new Border
            {
                Width = 4, Height = 22, CornerRadius = new CornerRadius(2), Background = Palette.Accent,
                VerticalAlignment = VerticalAlignment.Center, IsVisible = false
            };
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("10,30,*"), Height = 44 };
            grid.Children.Add(bar);
            var iconView = new PathIcon { Data = icon, Width = 20, Height = 20, Margin = new Thickness(4, 0, 0, 0) };
            Grid.SetColumn(iconView, 1);
            grid.Children.Add(iconView);
            var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            Grid.SetColumn(label, 2);
            grid.Children.Add(label);

            var item = new Button { Content = grid };
            item.Classes.Add("nav");
            item.Click += (_, _) => ShowPage(page, section);
            AddPage(page);
            _pages.Add((item, bar, page, section));
            return item;
        }

        private void ShowPage(Control page, string? section = null)
        {
            NoteMenuPage(page);
            _shownPage = page;
            section ??= _pages.FirstOrDefault(p => p.Page == page).Section ?? _deviceSettings.FirstOrDefault(s => s.Page == page)?.Section;
            foreach (var (item, bar, p, s) in _pages)
            {
                bool selected = p == page && s == section;
                item.Classes.Set("selected", selected);
                bar.IsVisible = selected;
            }
            var shown = page is LazyPage lazy ? lazy.Page : page;
            if (section != null && _sectionHandlers.TryGetValue(shown, out var handler))
            {
                if (_pageTitles.TryGetValue(shown, out var title)) title.Text = section;
                handler(section);
            }
            if (IsSettingsPage(page)) AddBackButton(page, shown);
            foreach (var p in _content.Children)
            {
                p.IsVisible = p == page;
                if (p is LazyPage { Child: { } child }) child.IsVisible = p == page;
            }
            UpdateSettingsGear();
        }

        private void ReloadSoon(bool refreshEq) => Dispatcher.UIThread.Post(() =>
        {
            LoadFromOwner();
            if (refreshEq) _ = _eq.RefreshEqAsync();
            _ = RefreshMultiroomAsync();
            _ = _amp.RefreshAmpAsync();
        });

        private Button? _spotifyNav;

        internal void OnSpotifyEnabledChanged()
        {
            if (_spotifyNav == null) return;
            bool on = _owner.SpotifyEnabled;
            _spotifyNav.IsVisible = on;
            if (!on && _pages.FirstOrDefault(p => p.Item == _spotifyNav).Page is { IsVisible: true } && _libraryPage != null) ShowPage(_libraryPage);
        }

        private Button? _tidalNav;
        private Control? _tidalPage;
        private Control? _spotifyPage;
        private string? _spotifyVolumeIp;
        private VolumeControls? _spotifyVolume;
        private Button? _deezerNav;
        private Control? _deezerPage;

        internal void OnDeezerEnabledChanged()
        {
            if (_deezerNav == null) return;
            bool on = _owner.DeezerEnabled;
            _deezerNav.IsVisible = on;
            if (!on && _deezerPage is { IsVisible: true } && _libraryPage != null) ShowPage(_libraryPage);
        }

        private Button? _plexNav;
        private Control? _plexPage;
        private Button? _embyNav;
        private Control? _embyPage;

        private static void SetNavText(Button? nav, string text)
        {
            if ((nav?.Content as Grid)?.Children.OfType<TextBlock>().FirstOrDefault() is { } label) label.Text = text;
        }

        internal void OnEmbyMusicEnabledChanged()
        {
            if (_embyNav == null) return;
            bool on = _owner.EmbyMusicEnabled;
            _embyNav.IsVisible = on;
            SetNavText(_embyNav, _owner.EmbyMusicTitle);
            if (!on && _embyPage is { IsVisible: true } && _libraryPage != null) ShowPage(_libraryPage);
        }

        internal void OnPlexEnabledChanged()
        {
            if (_plexNav == null) return;
            bool on = _owner.PlexEnabled;
            _plexNav.IsVisible = on;
            if (!on && _plexPage is { IsVisible: true } && _libraryPage != null) ShowPage(_libraryPage);
        }

        internal void OnTidalEnabledChanged()
        {
            if (_tidalNav == null) return;
            bool on = _owner.TidalEnabled;
            _tidalNav.IsVisible = on;
            if (!on && _tidalPage is { IsVisible: true } && _libraryPage != null) ShowPage(_libraryPage);
        }

        private void UpdateHomeTheaterNav()
        {
            if (_homeTheaterNav == null) return;
            bool any = _owner.HasWiimBar;
            _homeTheaterNav.IsVisible = any;
            if (!any && _pages.FirstOrDefault(p => p.Item == _homeTheaterNav).Page is { IsVisible: true } && _devicesPage != null) ShowPage(_devicesPage);
        }

        private void UpdateDeviceNav()
        {
            UpdateHomeTheaterNav();
            _deviceSettingsView?.UpdateRows();
        }

        private sealed class LazyPage(Func<Control> build, Action? built = null) : Decorator
        {
            public Control Page
            {
                get
                {
                    if (Child != null) return Child;
                    var page = build();
                    page.IsVisible = false;
                    Child = page;
                    built?.Invoke();
                    return page;
                }
            }
        }

        internal void OnActiveDeviceChanged()
        {
            ReloadSoon(refreshEq: true);
            UpdateTaskbar();
        }

        internal void OnPairedSubsChanged() => Dispatcher.UIThread.Post(RebuildDeviceCards);

        internal void OnDevicesAdded()
        {
            ReloadSoon(refreshEq: false);
            Dispatcher.UIThread.Post(() =>
            {
                _ = RefreshDeviceStatusesAsync();
                _ = RefreshMultiroomAsync();
            });
        }

        private void RefreshVisibleDevicePages()
        {
            foreach (var (page, refresh) in _devicePages)
                if (page.IsVisible) _ = refresh();
        }

        private void LoadFromOwner()
        {
            _loading = true;
            _followActive = _comboActive != _owner._deviceIp;
            bool activeChanged = _followActive && _comboActive != null;
            _comboActive = _owner._deviceIp;

            var current = _owner.AllDevices.FirstOrDefault(d => d.Ip == _owner._deviceIp);
            _lblDeviceName.Text = current.Name ?? "No device";
            _lblDeviceIp.Text = _owner._deviceIp;
            RebuildDeviceCards();

            UpdateDeviceNav();
            UpdateSettingsGear();
            Reloaded?.Invoke();

            _loading = false;
            _followActive = false;
            if (activeChanged) Dispatcher.UIThread.Post(RefreshVisibleDevicePages);
        }
    }
}
