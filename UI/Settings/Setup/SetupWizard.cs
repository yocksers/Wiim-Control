using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        internal sealed class SetupWizard : Window
        {
            private const double ContentWidth = 680;
            private const double ContentHeight = 650;
            private const double ScreenMargin = 80;

            private readonly WiimController _owner;
            private readonly bool _firstRun;
            private readonly ScaledContent _scaler;
            private readonly Border _root = new() { Width = ContentWidth, Height = ContentHeight, Padding = new Thickness(28, 24, 28, 20) };
            private readonly Panel _dots = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            private readonly Button _skip = Pill("Skip setup");
            private readonly Button _back = Pill("Back");
            private readonly Button _next = Pill("Next", accent: true);
            private readonly TextBlock _status = Muted(string.Empty);
            private readonly ScrollViewer _body = new();
            private readonly TextBlock _title = new() { Classes = { "title" }, TextWrapping = TextWrapping.Wrap };
            private readonly Func<(string Title, Control Body)>[] _steps;
            private int _step;
            private bool _finished;
            private bool _finishing;

            private readonly StackPanel _deviceRows = new();
            private readonly TextBlock _deviceStatus = Muted(string.Empty);
            private readonly Button _searchAgain = Pill("Search again");
            private List<KnownDevice> _devices = [];
            private string _mainIp;
            private Task _searching;

            private bool? _wired;
            private string? _answerFor;
            private HashSet<string>? _chosenOutputs;
            private bool _testing;

            internal bool Finished => _finished;

            internal SetupWizard(WiimController owner, bool firstRun)
            {
                _owner = owner;
                _firstRun = firstRun;
                _mainIp = owner._deviceIp;
                _steps = [WelcomeStep, DeviceStep, ComputerStep, ArtworkStep, MusicStep, FinishStep];

                Title = "Wiim Control";
                SizeToContent = SizeToContent.WidthAndHeight;
                CanResize = false;
                ShowInTaskbar = firstRun;
                WindowStartupLocation = firstRun ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
                WindowChrome.Apply(this);
                _scaler = new ScaledContent { Scale = owner.UiScale, Child = _root };
                Content = _scaler;

                _next.IsDefault = true;
                _next.MinWidth = 110;
                _next.HorizontalContentAlignment = HorizontalAlignment.Center;
                _next.Click += async (_, _) => await NextAsync();
                _back.Click += (_, _) => { LeaveStep(); Show(_step - 1); };
                _skip.Click += async (_, _) => await FinishAsync();
                _searchAgain.Click += (_, _) => _searching = SearchAsync();
                _root.Child = BuildFrame();
                _searching = SearchAsync();
                Show(0);
            }

            protected override void OnOpened(EventArgs e)
            {
                base.OnOpened(e);
                if (Screens.ScreenFromWindow(this) is not { } screen) return;
                double height = screen.WorkingArea.Height / screen.Scaling - ScreenMargin, width = screen.WorkingArea.Width / screen.Scaling;
                double fits = Math.Min(height / ContentHeight, width / ContentWidth);
                if (fits > 0 && _scaler.Scale > fits) _scaler.Scale = fits;
            }

            protected override async void OnClosing(WindowClosingEventArgs e)
            {
                base.OnClosing(e);
                if (_finished || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown or WindowCloseReason.OwnerWindowClosing) return;
                e.Cancel = true;
                await FinishAsync();
            }

            private Grid BuildFrame()
            {
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _back, _next } };
                var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 16, 0, 0) };
                footer.Children.Add(_skip);
                _dots.HorizontalAlignment = HorizontalAlignment.Center;
                _status.HorizontalAlignment = HorizontalAlignment.Center;
                _status.VerticalAlignment = VerticalAlignment.Center;
                _status.Margin = new Thickness(12, 0);
                var middle = new Panel { Children = { _dots, _status } };
                Grid.SetColumnSpan(middle, 3);
                footer.Children.Insert(0, middle);
                Grid.SetColumn(buttons, 2);
                footer.Children.Add(buttons);

                var frame = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
                _title.Margin = new Thickness(0, 0, 0, 16);
                frame.Children.Add(_title);
                Grid.SetRow(_body, 1);
                frame.Children.Add(_body);
                Grid.SetRow(footer, 2);
                frame.Children.Add(footer);
                return frame;
            }

            internal void Show(int step)
            {
                _step = Math.Clamp(step, 0, _steps.Length - 1);
                var (title, body) = _steps[_step]();
                _title.Text = Loc.T(title);
                body.Margin = new Thickness(0, 0, 12, 0);
                _body.Content = body;
                _body.Offset = default;
                bool last = _step == _steps.Length - 1;
                _back.IsVisible = _step > 0;
                _skip.IsVisible = !last;
                _skip.Content = Loc.T(_firstRun ? "Skip setup" : "Close");
                _back.Content = Loc.T("Back");
                _next.Content = Loc.T(last ? "Finish" : "Next");
                _dots.Children.Clear();
                for (int i = 0; i < _steps.Length; i++)
                    _dots.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = i == _step ? Palette.Accent : Palette.InputHover });
                _dots.IsVisible = true;
                _status.Text = string.Empty;
            }

            private async Task NextAsync()
            {
                if (_step == _steps.Length - 1)
                {
                    await FinishAsync();
                    return;
                }
                LeaveStep();
                Show(_step + 1);
            }

            private void LeaveStep()
            {
                if (_step == 1) SaveDevice();
                else if (_step == 2) SaveComputer();
            }

            private async Task FinishAsync()
            {
                if (_finishing) return;
                _finishing = true;
                if (_firstRun) LeaveStep();
                if (_firstRun && _owner._deviceIp.Length == 0)
                {
                    if (!_searching.IsCompleted)
                    {
                        _root.IsEnabled = false;
                        _dots.IsVisible = false;
                        _status.Text = "Looking for WiiM devices…";
                        await _searching;
                    }
                    SaveDevice();
                }
                _finished = true;
                Close();
            }

            private (string Title, Control Body) WelcomeStep()
            {
                var language = new FitComboBox();
                foreach (var (code, name) in Loc.Languages) language.Items.Add(ComboItem(code, name));
                language.SelectedIndex = Array.FindIndex(Loc.Languages, l => l.Code == Loc.Current);
                language.SelectionChanged += (_, _) =>
                {
                    if ((language.SelectedItem as ComboBoxItem)?.Tag is not string code || code == Loc.Current) return;
                    _owner.ApplyLanguage(code);
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => Show(0));
                };
                return ("Welcome to Wiim Control", new StackPanel
                {
                    Children =
                    {
                        Lead("Let's set up the most important things. It only takes a minute, and you can change everything later in the settings."),
                        Card(null, LabeledRow("Language", language))
                    }
                });
            }

            private async Task SearchAsync()
            {
                _searchAgain.IsEnabled = false;
                ShowDevices(searching: true);
                var found = await TryDiscoverDevicesAsync();
                foreach (var device in found) AddDevice(device);
                _searchAgain.IsEnabled = true;
                ShowDevices(searching: false);
            }

            private void AddDevice(KnownDevice device)
            {
                if (_devices.Any(d => d.Ip == device.Ip || SameDeviceId(d.Uuid, device.Uuid))) return;
                _devices.Add(device);
            }

            internal static string MainOf(IReadOnlyList<KnownDevice> devices, string chosen) =>
                devices.Any(d => d.Ip == chosen) ? chosen : devices.Count > 0 ? devices[0].Ip : string.Empty;

            private void ShowDevices(bool searching)
            {
                foreach (var known in _owner.AllDevices) AddDevice(known);
                _mainIp = MainOf(_devices, _mainIp);
                SetRows(_deviceRows, _devices.Select(DeviceRow));
                _searchAgain.Content = Loc.T("Search again");
                _deviceStatus.Text = Loc.T(searching ? "Looking for WiiM devices…"
                    : _devices.Count == 0 ? "No WiiM devices were found. Check that your WiiM is switched on and on the same network as this computer, or type its address below."
                    : _firstRun && _devices.Count > 1 ? "The other devices are added too. You can remove them later on the Devices page." : string.Empty);
                _deviceStatus.IsVisible = _deviceStatus.Text.Length > 0;
            }

            private Control DeviceRow(KnownDevice device)
            {
                var choice = new RadioButton { GroupName = "SetupDevice", IsChecked = device.Ip == _mainIp, VerticalAlignment = VerticalAlignment.Center };
                choice.IsCheckedChanged += (_, _) => { if (choice.IsChecked == true) _mainIp = device.Ip; };
                return ChoiceRow(choice, new ContentText { Text = device.Name }, new ContentText { Text = device.Ip, Classes = { "muted", "small" } });
            }

            private (string Title, Control Body) DeviceStep()
            {
                Detach(_deviceRows);
                Detach(_deviceStatus);
                Detach(_searchAgain);
                ShowDevices(!_searching.IsCompleted);
                var address = new TextBox { PlaceholderText = "IP address or network name", Width = FieldWidth };
                var add = Pill("Add");
                async Task AddTypedAsync()
                {
                    if (string.IsNullOrWhiteSpace(address.Text) || !add.IsEnabled) return;
                    if (CleanDeviceAddress(address.Text) is not { } ip)
                    {
                        await Dialogs.MessageAsync(this, $"\"{address.Text.Trim()}\" isn't an IP address or network name. Enter something like 192.168.1.20.", _scaler.Scale);
                        return;
                    }
                    add.IsEnabled = false;
                    var probe = await _owner.ProbeDeviceAsync(ip);
                    add.IsEnabled = true;
                    if (probe == null && !await Dialogs.ConfirmAsync(this, $"Couldn't reach a WiiM device at {ip}. Check that it's switched on and on the same " +
                            "network as this computer. Add it anyway?", _scaler.Scale)) return;
                    var device = new KnownDevice(probe?.Name is { Length: > 0 } name ? name : $"WiiM device {_devices.Count + 1}", ip, probe?.Uuid ?? string.Empty);
                    AddDevice(device);
                    _mainIp = _devices.First(d => d.Ip == ip || SameDeviceId(d.Uuid, device.Uuid)).Ip;
                    address.Text = string.Empty;
                    ShowDevices(!_searching.IsCompleted);
                }
                add.Click += async (_, _) => await AddTypedAsync();
                address.KeyDown += async (_, e) =>
                {
                    if (e.Key != Key.Enter || string.IsNullOrWhiteSpace(address.Text)) return;
                    e.Handled = true;
                    await AddTypedAsync();
                };
                var typed = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { address, add } };
                _searchAgain.HorizontalAlignment = HorizontalAlignment.Left;
                _searchAgain.Margin = new Thickness(0, 8, 0, 0);
                return ("Your WiiM", new StackPanel
                {
                    Children =
                    {
                        Lead("Choose the WiiM you use most. Wiim Control starts with this one, and the volume keys and the tray menu control it."),
                        Card(null, _deviceRows, _deviceStatus, _searchAgain),
                        Card(null, LabeledRow("Is it missing?", typed))
                    }
                });
            }

            private void SaveDevice()
            {
                if (_devices.FirstOrDefault(d => d.Ip == _mainIp) is not { Ip: not null } main) return;
                _owner.UseSetupDevices(main, _firstRun ? _devices : [main]);
                if (!_firstRun || _answerFor == null || _answerFor == _mainIp) return;
                _answerFor = _mainIp;
                SaveComputer();
            }

            private (string Title, Control Body) ComputerStep()
            {
                if (_answerFor != _mainIp)
                {
                    _answerFor = _mainIp;
                    _chosenOutputs = null;
                    if (!_firstRun) _wired = _owner.IsComputerWired(_mainIp);
                }
                var details = new StackPanel();
                var yes = new RadioButton { GroupName = "SetupWired", IsChecked = _wired == true, VerticalAlignment = VerticalAlignment.Center };
                var no = new RadioButton { GroupName = "SetupWired", IsChecked = _wired == false, VerticalAlignment = VerticalAlignment.Center };
                void Update()
                {
                    details.IsVisible = _wired == true;
                    if (_wired == true) ShowOutputs(details);
                }
                yes.IsCheckedChanged += (_, _) => { if (yes.IsChecked == true) { _wired = true; Update(); } };
                no.IsCheckedChanged += (_, _) => { if (no.IsChecked == true) { _wired = false; Update(); } };
                Update();
                var body = new StackPanel
                {
                    Children =
                    {
                        Lead(_mainIp.Length == 0
                            ? "Is this computer connected to your WiiM with a cable, for example optical, USB, HDMI or line in?"
                            : Loc.F("Is this computer connected to {0} with a cable, for example optical, USB, HDMI or line in?", _owner.DeviceNameOf(_mainIp))),
                        Card(null,
                            ChoiceRow(yes, new TextBlock { Text = "Yes, with a cable" }, Small("The WiiM shows and controls what this computer plays while it's on that input.")),
                            ChoiceRow(no, new TextBlock { Text = "No" }, Small("The WiiM plays from the network, a TV or something else.")),
                            details)
                    }
                };
                if (OperatingSystem.IsWindows())
                {
                    var keys = new ToggleSwitch { IsChecked = _owner._volumeKeys };
                    keys.IsCheckedChanged += (_, _) => _owner.SetVolumeKeys(keys.IsChecked == true);
                    body.Children.Add(Card("Volume keys", Described(ToggleRow("Volume keys control the WiiM device", keys),
                        "When this is off, the keyboard's volume and mute keys change this computer's volume as usual.")));
                }
                else if (OperatingSystem.IsLinux())
                {
                    var portal = new ToggleSwitch { IsChecked = _owner._linuxPortalShortcuts };
                    bool setting = false;
                    portal.IsCheckedChanged += async (_, _) =>
                    {
                        if (setting) return;
                        bool wanted = portal.IsChecked == true;
                        portal.IsEnabled = false;
                        bool ok = await _owner.SetLinuxPortalShortcutsAsync(wanted);
                        portal.IsEnabled = true;
                        if (!wanted || ok) return;
                        setting = true;
                        portal.IsChecked = false;
                        setting = false;
                        await Dialogs.MessageAsync(this, "Your desktop didn't allow this. You can set your own shortcuts on the Media keys page instead.", _scaler.Scale);
                    };
                    body.Children.Add(Card("Volume keys", Described(ToggleRow("Use the desktop's global shortcuts for the volume keys", portal),
                        "The keyboard's volume keys then change the WiiM's volume.")));
                }
                else
                {
                    body.Children.Add(Card("Volume keys",
                        Muted("macOS doesn't let apps take over the volume keys. You can set your own shortcuts on the Media keys page later.")));
                }
                return ("This computer", body);
            }

            private void ShowOutputs(StackPanel details)
            {
                var outputs = _owner.ActiveOutputDevices();
                _chosenOutputs ??= InitialOutputs(outputs.Select(o => o.Id).ToList(), _owner.DisabledOutputsOf(_mainIp), ComputerOutputs.DefaultId());
                var rows = new List<Control>
                {
                    new TextBlock { Text = "Which output is the cable plugged into?", FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 4) }
                };
                foreach (var (id, name) in outputs)
                {
                    var box = new CheckBox { IsChecked = _chosenOutputs.Contains(id), VerticalAlignment = VerticalAlignment.Center };
                    box.IsCheckedChanged += (_, _) => { if (box.IsChecked == true) _chosenOutputs.Add(id); else _chosenOutputs.Remove(id); };
                    var test = Pill("Test");
                    ToolTip.SetTip(test, "Plays a quiet test sound on this output");
                    test.Click += async (_, _) => await TestOutputAsync(id, test);
                    rows.Add(ChoiceRow(box, new ContentText { Text = name }, null, test));
                }
                rows.Add(outputs.Count == 0
                    ? Muted("No playback devices found")
                    : Muted("Not sure? Switch the WiiM to the input the cable is plugged into, then click Test until you hear the sound from its speakers."));
                SetRows(details, rows);
            }

            internal static HashSet<string> InitialOutputs(IReadOnlyList<string> outputs, IReadOnlySet<string> disabled, string? current)
            {
                var enabled = outputs.Where(id => !disabled.Contains(id)).ToList();
                bool chosenBefore = enabled.Count < outputs.Count;
                var start = chosenBefore || current == null || !outputs.Contains(current) ? enabled : [current];
                return new HashSet<string>(start, StringComparer.OrdinalIgnoreCase);
            }

            private async Task TestOutputAsync(string id, Button button)
            {
                if (_testing) return;
                _testing = true;
                button.IsEnabled = false;
                bool ok = await OutputTest.PlayAsync(id);
                button.IsEnabled = true;
                _testing = false;
                if (!ok) await Dialogs.MessageAsync(this, "The test sound couldn't be played on this output.", _scaler.Scale);
            }

            private void SaveComputer()
            {
                if (_wired is not { } wired) return;
                IEnumerable<string> disabled = _owner.DisabledOutputsOf(_mainIp);
                if (wired && _chosenOutputs is { Count: > 0 } chosen)
                {
                    var outputs = _owner.ActiveOutputDevices().Select(o => o.Id).ToList();
                    disabled = disabled.Except(outputs, StringComparer.OrdinalIgnoreCase).Concat(outputs.Where(id => !chosen.Contains(id))).ToList();
                }
                if (_firstRun) _owner.UseSetupComputerLink(_mainIp, wired, disabled.ToList());
                else _owner.SetComputerLink(_mainIp, wired, disabled.ToList());
            }

            private (string Title, Control Body) ArtworkStep()
            {
                var online = new ToggleSwitch { IsChecked = _owner.OnlineArtwork };
                var artist = new ToggleSwitch { IsChecked = _owner.ArtistPhotoFallback, IsEnabled = _owner.OnlineArtwork };
                online.IsCheckedChanged += (_, _) =>
                {
                    _owner.OnlineArtwork = online.IsChecked == true;
                    artist.IsEnabled = _owner.OnlineArtwork;
                };
                artist.IsCheckedChanged += (_, _) => _owner.ArtistPhotoFallback = artist.IsChecked == true;
                return ("Artwork", new StackPanel
                {
                    Children =
                    {
                        Lead("Some music comes without a cover, for example internet radio. Wiim Control can look for the missing covers online."),
                        Card(null,
                            ToggleRow("Look up artwork online", online),
                            Muted("The artist, title and album of songs without a cover, or the channel and title of a video, are then sent to Deezer and " +
                                  "Apple, and to MusicBrainz when those two have no cover."),
                            Described(ToggleRow("Use the artist's photo when no cover is found", artist),
                                "Shows a photo of the artist from Deezer when no album cover can be found."))
                    }
                });
            }

            private (string Title, Control Body) MusicStep()
            {
                var rows = new StackPanel();
                var server = new ToggleSwitch { IsChecked = _owner.MusicServerOn };
                void Update()
                {
                    SetRows(rows, _owner.MusicFolders.Select(folder =>
                    {
                        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                        row.Children.Add(new ContentText { Text = folder, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                        var (remove, _) = IconButton(Icons.Delete);
                        ToolTip.SetTip(remove, "Stop sharing this folder. The files on your computer aren't touched.");
                        remove.Click += (_, _) => { _owner.RemoveMusicFolder(folder); Update(); };
                        Grid.SetColumn(remove, 1);
                        row.Children.Add(remove);
                        return row;
                    }));
                }
                server.IsCheckedChanged += (_, _) => _owner.SetMusicServer(server.IsChecked == true);
                var add = Pill("Add folder");
                add.HorizontalAlignment = HorizontalAlignment.Left;
                add.Margin = new Thickness(0, 6, 0, 10);
                add.Click += async (_, _) =>
                {
                    var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Loc.T("Add a folder with music"), AllowMultiple = true });
                    foreach (var folder in picked)
                    {
                        string path = folder.TryGetLocalPath() ?? string.Empty;
                        if (path.Length == 0 || _owner.AddMusicFolder(path) == MusicFolderAdded.NotFound)
                            await Dialogs.MessageAsync(this, "That folder can't be used. Choose a folder on this computer or on a connected drive.", _scaler.Scale);
                    }
                    Update();
                };
                Update();
                return ("Your music", new StackPanel
                {
                    Children =
                    {
                        Lead("Do you have music files on this computer? Add the folders and turn on the DLNA server to play them on your WiiM. Skip this if you only stream."),
                        Card("Folders", rows, add, Described(ToggleRow("DLNA server", server),
                            "Shares the music in these folders on your home network, and you find it under Browse. Your firewall may ask for permission."))
                    }
                });
            }

            private (string Title, Control Body) FinishStep()
            {
                var tiles = new WrapPanel();
                foreach (var theme in _owner.AllThemes)
                    tiles.Children.Add(ThemesPage.ThemeTile(theme, theme.Name == ThemeEngine.Current.Name, use =>
                    {
                        _owner.UseTheme(use);
                        Show(_step);
                    }));
                var autoStart = new ToggleSwitch { IsChecked = IsAutoStartEnabled() };
                autoStart.IsCheckedChanged += (_, _) => _owner.SetAutoStartSetting(autoStart.IsChecked == true);
                var updates = new ToggleSwitch { IsChecked = _owner._checkUpdates };
                updates.IsCheckedChanged += (_, _) => _owner.SetCheckUpdates(updates.IsChecked == true);
                return ("Almost done", new StackPanel
                {
                    Children =
                    {
                        Card("Theme", tiles),
                        Card(null, ToggleRow(AutoStart.Label, autoStart), ToggleRow("Check for new versions of Wiim Control", updates)),
                        Muted("You can run this setup again from the General page.")
                    }
                });
            }

            private static void Detach(Control control) => (control.Parent as Panel)?.Children.Remove(control);

            private static TextBlock Lead(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16) };

            private static TextBlock Small(string text) => new() { Text = text, Classes = { "muted", "small" }, TextWrapping = TextWrapping.Wrap };

            private static Grid ChoiceRow(Avalonia.Controls.Primitives.ToggleButton choice, TextBlock name, TextBlock? detail, Control? action = null)
            {
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 12, 0) };
                name.TextWrapping = TextWrapping.Wrap;
                text.Children.Add(name);
                if (detail != null) text.Children.Add(detail);
                var row = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), MinHeight = 46, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand)
                };
                row.Children.Add(choice);
                Grid.SetColumn(text, 1);
                row.Children.Add(text);
                if (action != null)
                {
                    Grid.SetColumn(action, 2);
                    row.Children.Add(action);
                }
                text.Tapped += (_, _) => choice.IsChecked = choice is RadioButton || choice.IsChecked != true;
                return row;
            }
        }
    }
}
