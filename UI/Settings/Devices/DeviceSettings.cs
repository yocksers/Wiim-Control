using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const string GroupSound = "Sound";
        private const string GroupConnections = "Connections";
        private const string GroupTimers = "Timers";
        private const string GroupDevice = "Device";
        private const string SettingEqualizer = "Equalizer";
        private const string SettingDynamicEq = "Dynamic-EQ";
        private const string SettingSleepTimer = "Sleep timer";
        private static readonly string[] MenuSettings = [SettingEqualizer, SettingDynamicEq, SettingSleepTimer];

        private sealed record DeviceSetting(string Group, string Text, StreamGeometry Icon, Control Page, Func<DeviceReading, Task<string?>> Read, string Otherwise,
            Action? Fill = null, Func<string?>? Picked = null, string? Section = null, Func<string, bool>? Has = null, Action? Refresh = null);

        private sealed class DeviceReading(WiimController owner, string ip, string statusEx)
        {
            private Task<(bool Reachable, SubwooferInfo? Info, HighPassFilter? HighPass, List<PairedSub>? WiimSubs, bool WiredOutput)>? _subwoofer;
            private Task<NetworkInfo?>? _network;

            public string Ip => ip;
            public string StatusEx => statusEx;
            public Task<(bool Reachable, SubwooferInfo? Info, HighPassFilter? HighPass, List<PairedSub>? WiimSubs, bool WiredOutput)> Subwoofer =>
                _subwoofer ??= owner.GetSubwooferAsync(ip);
            public Task<NetworkInfo?> Network => _network ??= ReadNetworkAsync();

            private async Task<NetworkInfo?> ReadNetworkAsync() =>
                ParseNetworkInfo(statusEx, new NetworkSettings(null, null, null, null, await owner.SendToDeviceAsync(ip, "getPowerModeTime")));
        }

        private readonly List<DeviceSetting> _deviceSettings = [];
        private DeviceSettingsPage? _deviceSettingsView;
        private LazyPage? _deviceSettingsPage;
        private Control? _shownPage;
        private Control? _settingsReturn;
        private string? _settingsFor;
        private Button? _settingsGear;
        private readonly HashSet<Control> _withBackButton = [];

        private bool IsWiim(string ip) => _owner._knownDevices.Any(d => d.Ip == ip);

        private bool IsSettingsPage(Control? page) => page != null && (page == _deviceSettingsPage || _deviceSettings.Any(s => s.Page == page));

        private static string OnWith(string? detail) => string.IsNullOrEmpty(detail) ? Loc.T("On") : $"{Loc.T("On")} · {detail}";

        private static Func<DeviceReading, Task<string?>> Fixed(string text) => _ => Task.FromResult<string?>(Loc.T(text));

        private void AddDeviceSettingsPage()
        {
            _deviceSettingsView = new DeviceSettingsPage(this);
            _deviceSettingsPage = new LazyPage(_deviceSettingsView.Build);
            AddPage(_deviceSettingsPage);
            foreach (var setting in _deviceSettings) AddPage(setting.Page);
            Reloaded += _deviceSettingsView.OnReloaded;
        }

        private void AddPage(Control page)
        {
            if (_content.Children.Contains(page)) return;
            page.IsVisible = false;
            _content.Children.Add(page);
        }

        private void RememberSettingsReturn()
        {
            if (!IsSettingsPage(_shownPage)) _settingsReturn = _shownPage;
        }

        private void ShowDeviceSettings(string ip)
        {
            if (_deviceSettingsPage == null || _deviceSettingsView == null || !IsWiim(ip)) return;
            RememberSettingsReturn();
            _settingsFor = ip;
            ShowPage(_deviceSettingsPage);
            _deviceSettingsView.Show(ip);
        }

        private void OpenDeviceSetting(string ip, string text)
        {
            if (_deviceSettings.FirstOrDefault(s => s.Text == text) is not { } setting) return;
            RememberSettingsReturn();
            _settingsFor = _openFor = ip;
            bool wasLoading = _loading;
            try
            {
                _loading = true;
                setting.Fill?.Invoke();
                _loading = wasLoading;
                ShowPage(setting.Page, setting.Section);
                setting.Refresh?.Invoke();
            }
            finally
            {
                _loading = wasLoading;
                _openFor = null;
            }
        }

        private void LeaveSettingsPage(Control page)
        {
            if (page == _deviceSettingsPage)
            {
                if ((_settingsReturn ?? _devicesPage) is { } back) ShowPage(back);
                return;
            }
            string? ip = _deviceSettings.FirstOrDefault(s => s.Page == page)?.Picked?.Invoke() ?? _settingsFor;
            if (ip != null && IsWiim(ip)) ShowDeviceSettings(ip);
            else if (_devicesPage != null) ShowPage(_devicesPage);
        }

        private void AddBackButton(Control page, Control shown)
        {
            if (!_pageTitles.TryGetValue(shown, out var title) || title.Parent is not Panel row || !_withBackButton.Add(shown)) return;
            var (back, icon) = IconButton(Icons.ChevronLeft);
            icon.Width = icon.Height = 18;
            back.VerticalAlignment = VerticalAlignment.Center;
            back.Margin = new Thickness(-10, 0, 6, 0);
            ToolTip.SetTip(back, page == _deviceSettingsPage ? "Back" : "Back to the device's settings");
            back.Click += (_, _) => LeaveSettingsPage(page);
            _pageBacks[page] = () =>
            {
                LeaveSettingsPage(page);
                return true;
            };
            row.Children.Insert(0, back);
        }

        private Button SettingsGear()
        {
            var (gear, icon) = IconButton(Icons.Settings);
            icon.Width = icon.Height = 18;
            gear.Width = gear.Height = 32;
            gear.Padding = new Thickness(0);
            gear.MinHeight = 0;
            gear.VerticalAlignment = VerticalAlignment.Top;
            gear.Margin = new Thickness(0, 0, 2, 0);
            ToolTip.SetTip(gear, "Settings for this device");
            gear.Click += (_, _) => ShowDeviceSettings(_owner._deviceIp);
            return _settingsGear = gear;
        }

        private void UpdateSettingsGear()
        {
            if (_settingsGear == null) return;
            _settingsGear.IsVisible = IsWiim(_owner._deviceIp);
            if (IsSettingsPage(_shownPage) && _settingsFor == _owner._deviceIp) _settingsGear.Foreground = Palette.AccentText;
            else _settingsGear.ClearValue(ForegroundProperty);
        }

        private Button GroupSettingsButton(string leader, List<string> members)
        {
            var own = members.Where(IsWiim).ToList();
            if (own.Count < 2) return DeviceSettingsButton(leader);
            var (button, _) = IconPill(Icons.Settings, "Settings for the devices in this group");
            button.Classes.Add("flat");
            button.Click += (_, _) => ShowDropdown(button, own.Select(ip => DropdownName(DeviceName(ip), () =>
            {
                ShowDeviceSettings(ip);
                return Task.CompletedTask;
            })).ToList());
            return button;
        }

        private Button DeviceSettingsButton(string ip)
        {
            var (button, _) = IconPill(Icons.Settings, "Settings for this device");
            button.Classes.Add("flat");
            button.IsVisible = IsWiim(ip);
            button.Click += (_, _) => ShowDeviceSettings(ip);
            return button;
        }

        private IEnumerable<DropdownChoice> SettingChoices(string ip) => !IsWiim(ip) ? [] : MenuSettings.Select(text => DropdownAction(text, () =>
        {
            OpenDeviceSetting(ip, text);
            return Task.CompletedTask;
        }));

        private async Task<string?> EqualizerTextAsync(DeviceReading device)
        {
            var modesTask = _owner.GetEqSourceModesAsync(device.Ip);
            if (await _owner.GetEqStateAsync(device.Ip) is not { } current) return null;
            var modes = await modesTask;
            if (modes?.FirstOrDefault(m => m.Source == current.Source) is not { } mode) return current.Enabled ? NameOrOn(current.Name) : Loc.T("Off");
            if (!mode.Enabled) return Loc.T("Off");
            return NameOrOn(mode.PluginUri == PeqPlugin ? (await _owner.GetPeqStateAsync(device.Ip, mode.Source))?.Name : current.Name);

            static string NameOrOn(string? name) => string.IsNullOrEmpty(name) ? Loc.T("On") : name;
        }

        private async Task<string?> RoomFitTextAsync(DeviceReading device) =>
            await _owner.GetRoomFitStateAsync(device.Ip) is not { } state ? Loc.T("Not set up") : state.Enabled ? OnWith(state.Active) : Loc.T("Off");

        private Task<string?> DynamicEqTextAsync(DeviceReading device) =>
            Task.FromResult<string?>(Loc.T(_owner.LoudnessFor(device.Ip).On ? "On" : "Off"));

        private Task<string?> InputTextAsync(DeviceReading device) =>
            Task.FromResult(_statuses.ContainsKey(device.Ip) ? Loc.T(InputTextOf(device.Ip)) : null);

        private async Task<string?> OutputTextAsync(DeviceReading device)
        {
            var page = await _owner.GetOutputPageAsync(device.Ip);
            if (page.Output is not { } output) return page.OutputName is { } name ? Loc.T(name) : null;
            if (output.CastOut) return Loc.T("DLNA out");
            if (output.BluetoothOut) return output.BluetoothName.Length > 0 ? output.BluetoothName : Loc.T("Bluetooth out");
            if (output.Choices.FirstOrDefault(c => c.Mode == output.ActiveMode) is { } choice) return Loc.T(choice.Name);
            string? hardware = await _owner.SendToDeviceAsync(device.Ip, "getNewAudioOutputHardwareMode");
            if (JsonField(hardware, "source") == "1") return Loc.T("Bluetooth out");
            return int.TryParse(JsonField(hardware, "hardware"), out int mode) ? Loc.T(OutputName(mode, mini: IsWiimMini(ProjectOf(device.StatusEx)))) : null;
        }

        private static async Task<string?> SubOutTextAsync(DeviceReading device)
        {
            var (_, sub, _, wiimSubs, wired) = await device.Subwoofer;
            if (!wired && wiimSubs?.Any(s => s.Online) != true) return Loc.T(wiimSubs is { Count: > 0 } ? "Not connected" : "Not set up");
            return sub == null ? null : !sub.Enabled ? Loc.T("Off") : !sub.Plugged ? Loc.T("Not connected") : OnWith($"{sub.Crossover:0.#} Hz");
        }

        private static async Task<string?> HighPassTextAsync(DeviceReading device) =>
            (await device.Subwoofer).HighPass is not { } filter ? null : filter.Enabled ? OnWith($"{filter.Frequency} Hz") : Loc.T("Off");

        private static async Task<string?> NetworkTextAsync(DeviceReading device) => await device.Network is not { } network ? null
            : network.Wired ? Loc.T("Ethernet")
            : network.Rssi is int rssi ? $"{Loc.T("Wi-Fi strength")}: {Loc.T(SignalName(rssi))}"
            : Loc.T("Wi-Fi");

        internal static string? StandbyText(int? seconds) => seconds switch
        {
            null or <= 0 => null,
            3600 => Loc.T("After 1 hour"),
            > 3600 when seconds % 3600 == 0 => Loc.F("After {0} hours", seconds / 3600),
            _ => Loc.F("After {0} min", (seconds + 59) / 60)
        };

        private static async Task<string?> StandbyTextAsync(DeviceReading device) => StandbyText((await device.Network)?.StandbySeconds);

        private async Task<string?> AlarmsTextAsync(DeviceReading device) =>
            await _owner.GetAlarmsAsync(device.Ip) is not { Count: > 0 } alarms ? null
            : alarms.Count(a => a.Enabled) is var on and > 0 ? OnWith(on > 1 ? on.ToString() : null) : Loc.T("Off");

        private async Task<string?> SleepTextAsync(DeviceReading device)
        {
            var trackEnd = _owner.GetEndOfTrackAsync(device.Ip);
            int left = await _owner.GetSleepSecondsAsync(device.Ip);
            return Loc.T(await trackEnd == true ? "Stops after this track" : left > 0 ? SleepPage.TimeLeft(left) : "Off");
        }

        private async Task<string?> RemoteTextAsync(DeviceReading device) => await _owner.GetRemoteAsync(device.Ip) is not { } remote ? null
            : !remote.Connected ? Loc.T("Not connected")
            : remote.Battery is int battery ? $"{Loc.T("Connected")} · {battery}%" : Loc.T("Connected");

        private static Task<string?> DeviceInfoTextAsync(DeviceReading device) => Task.FromResult(
            ParseDeviceInfo(device.StatusEx) is not { } info ? null : info.Update != null ? $"{info.Model} · {Loc.T("Update available")}" : info.Model);

        private sealed class DeviceSettingsPage(SettingsWindow window)
        {
            private const double ThreeColumnsFrom = 940;
            private const double TwoColumnsFrom = 560;
            private const double ColumnGap = 14;
            private const double RowHeight = 54;
            private const double RowInset = 10;
            private static readonly string[][][] Arrangements =
            [
                [[GroupSound, GroupConnections, GroupTimers, GroupDevice]],
                [[GroupSound, GroupDevice], [GroupConnections, GroupTimers]],
                [[GroupSound], [GroupConnections, GroupTimers], [GroupDevice]]
            ];

            private sealed record SettingRow(DeviceSetting Setting, Button Button, Border Separator, TextBlock Value);

            private readonly TextBlock _status = Subtitle();
            private readonly Grid _grid = new() { ColumnSpacing = ColumnGap };
            private readonly Dictionary<string, Border> _groups = [];
            private readonly List<SettingRow> _rows = [];
            private readonly Dictionary<(string Ip, string Text), string> _values = [];
            private Control? _page;
            private string? _ip;
            private int _columns;
            private int _version;

            internal static int ColumnsFor(double width) => width >= ThreeColumnsFrom ? 3 : width >= TwoColumnsFrom ? 2 : 1;

            public Control Build()
            {
                foreach (var group in window._deviceSettings.GroupBy(s => s.Group)) _groups[group.Key] = Card(group.Key, BuildRows(group));
                Arrange(ColumnsFor(double.MaxValue));
                _grid.SizeChanged += (_, e) => Arrange(ColumnsFor(e.NewSize.Width));
                _status.Text = "Device settings";
                return _page = window.Page(string.Empty, _status, [], _grid);
            }

            private StackPanel BuildRows(IEnumerable<DeviceSetting> settings)
            {
                var list = new StackPanel { Margin = new Thickness(-RowInset, 0, -RowInset, -6) };
                foreach (var setting in settings)
                {
                    var separator = new Border { Classes = { "navseparator" }, Margin = new Thickness(RowInset + 42, 0, RowInset, 0) };
                    list.Children.Add(separator);
                    var value = new TextBlock { Classes = { "muted", "small" }, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
                    var button = BuildRow(setting, value);
                    list.Children.Add(button);
                    _rows.Add(new SettingRow(setting, button, separator, value));
                }
                return list;
            }

            private Button BuildRow(DeviceSetting setting, TextBlock value)
            {
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("42,*,Auto"), Height = RowHeight, Margin = new Thickness(RowInset, 0) };
                grid.Children.Add(new PathIcon { Data = setting.Icon, Width = 20, Height = 20, Margin = new Thickness(4, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left });
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = setting.Text }, value } };
                Grid.SetColumn(text, 1);
                grid.Children.Add(text);
                var chevron = new PathIcon { Data = Icons.ChevronRight, Width = 12, Height = 12, Foreground = Palette.TextDim, Margin = new Thickness(12, 0, 0, 0) };
                Grid.SetColumn(chevron, 2);
                grid.Children.Add(chevron);
                var button = new Button { Content = grid, Margin = new Thickness(0), Cursor = new Cursor(StandardCursorType.Hand) };
                button.Classes.Add("nav");
                button.Click += (_, _) =>
                {
                    if (_ip != null) window.OpenDeviceSetting(_ip, setting.Text);
                };
                return button;
            }

            private void Arrange(int columns)
            {
                if (columns == _columns) return;
                _columns = columns;
                foreach (var old in _grid.Children.OfType<StackPanel>()) old.Children.Clear();
                _grid.Children.Clear();
                _grid.ColumnDefinitions.Clear();
                foreach (var names in Arrangements[columns - 1])
                {
                    var column = new StackPanel();
                    foreach (string name in names)
                        if (_groups.TryGetValue(name, out var card)) column.Children.Add(card);
                    Grid.SetColumn(column, _grid.ColumnDefinitions.Count);
                    _grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
                    _grid.Children.Add(column);
                }
            }

            public void Show(string ip)
            {
                if (_page == null) return;
                _ip = ip;
                window._pageTitles[_page].Text = window.DeviceName(ip);
                foreach (var row in _rows)
                {
                    row.Value.Text = _values.GetValueOrDefault((ip, row.Setting.Text), " ");
                    row.Value.IsVisible = true;
                }
                UpdateRows();
                _ = LoadAsync(ip, ++_version);
            }

            public void OnReloaded()
            {
                if (_page is not { IsVisible: true } || _ip is not { } ip) return;
                if (window.IsWiim(ip)) window._pageTitles[_page].Text = window.DeviceName(ip);
                else if (window._devicesPage != null) window.ShowPage(window._devicesPage);
                UpdateRows();
            }

            public void UpdateRows()
            {
                if (_ip is not { } ip) return;
                foreach (var group in _rows.GroupBy(r => r.Setting.Group))
                {
                    bool before = false;
                    foreach (var row in group)
                    {
                        bool has = row.Setting.Has?.Invoke(ip) != false;
                        row.Button.IsVisible = has;
                        row.Separator.IsVisible = has && before;
                        before |= has;
                    }
                }
            }

            private async Task LoadAsync(string ip, int version)
            {
                string? status = await window._owner.SendToDeviceAsync(ip, "getStatusEx");
                if (version != _version) return;
                _status.Text = status == null ? "Not reachable" : "Device settings";
                if (status == null)
                {
                    foreach (var row in _rows) row.Value.IsVisible = _values.ContainsKey((ip, row.Setting.Text));
                    return;
                }
                var reading = new DeviceReading(window._owner, ip, status);
                await Task.WhenAll(_rows.Select(row => LoadRowAsync(row, reading, version)).Append(CheckSupportAsync(ip, version)));
            }

            private async Task LoadRowAsync(SettingRow row, DeviceReading reading, int version)
            {
                string text = await row.Setting.Read(reading) ?? Loc.T(row.Setting.Otherwise);
                _values[(reading.Ip, row.Setting.Text)] = text;
                if (version == _version) row.Value.Text = text;
            }

            private async Task CheckSupportAsync(string ip, int version)
            {
                await window._owner.CheckSubwooferSupportAsync(ip);
                if (version == _version) UpdateRows();
            }
        }
    }
}
