using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed class BarHomeTheaterPage(SettingsWindow window)
        {
            private readonly ComboBox _cboBar = new FitComboBox();
            private readonly TextBlock _status = new() { Classes = { "muted" } };
            private readonly StackPanel _body = new();
            private bool _busy;
            private int _version;

            public void FillDevices()
            {
                string? selected = AmpOf(_cboBar);
                var bars = window._owner._knownDevices.Where(d => window._owner.IsKnownWiimBar(d.Ip)).ToList();
                _cboBar.Items.Clear();
                foreach (var d in bars) _cboBar.Items.Add(ComboItem(d.Ip, d.Name));
                int index = bars.FindIndex(d => d.Ip == (selected ?? window._owner._deviceIp));
                _cboBar.SelectedIndex = index >= 0 ? index : bars.Count > 0 ? 0 : -1;
            }

            public void Select(string ip)
            {
                FillDevices();
                int index = _cboBar.Items.OfType<ComboBoxItem>().ToList().FindIndex(i => i.Tag as string == ip);
                if (index >= 0) _cboBar.SelectedIndex = index;
            }

            public Control Build()
            {
                var refresh = Pill("Refresh");
                refresh.Click += async (_, _) => await RefreshAsync();
                ToolTip.SetTip(_cboBar, "The WiiM Bar whose home theater is shown");
                _cboBar.SelectionChanged += async (_, _) => { if (!window._loading) await RefreshAsync(); };
                var page = window.Page("Home Theater", _status, [_cboBar, refresh], _body);
                page.PropertyChanged += async (_, e) =>
                {
                    if (e.Property == Avalonia.Visual.IsVisibleProperty && page.IsVisible)
                    {
                        FillDevices();
                        await RefreshAsync();
                    }
                };
                return page;
            }

            private async Task RefreshAsync()
            {
                if (_busy) return;
                int version = ++_version;
                if (AmpOf(_cboBar) is not { } barIp)
                {
                    SetRows(_body, [Card(null, Muted("None of your devices is a WiiM Bar."))]);
                    return;
                }
                if (_body.Children.Count == 0) SetRows(_body, [Card(null, Muted("Loading…"))]);
                _status.Text = "Checking…";
                var devices = await window._owner.GetHomeTheaterDevicesAsync();
                var stateTask = window._owner.GetHomeTheaterAsync(barIp, devices);
                var levelsTask = window._owner.GetBarLevelsAsync(barIp);
                await Task.WhenAll(stateTask, levelsTask);
                var state = stateTask.Result;
                var surrounds = Members(state, SurroundLeftChannel, SurroundRightChannel, SurroundBothChannel);
                string barName = devices.FirstOrDefault(d => d.Ip == barIp)?.Name ?? "WiiM Bar";
                var aligned = new List<(string Ip, string Name)> { (barIp, barName) };
                aligned.AddRange(surrounds.Select(m => devices.FirstOrDefault(d => SameUuid(d.Uuid, m.Uuid)))
                    .OfType<HomeTheaterDevice>().DistinctBy(d => d.Ip).Select(d => (d.Ip, d.Name)));
                var delays = surrounds.Count > 0 ? await window._owner.GetBarDelaysAsync(aligned) : [];
                if (version != _version) return;
                _status.Text = !state.Supported ? "Not reachable" : state.Members.Count == 0 ? "Not set up" : state.Active ? "On" : "Off";
                SetRows(_body, BuildCards(barIp, barName, state, levelsTask.Result, delays));
            }

            private static bool SameUuid(string a, string b) => SameDeviceId(a, b);

            private static List<HomeTheaterMember> Members(HomeTheaterState state, params int[] channels) =>
                state.Members.Where(m => channels.Contains(m.Channel)).ToList();

            private List<Control> BuildCards(string barIp, string barName, HomeTheaterState state, BarLevels levels, List<BarDelay> delays)
            {
                if (!state.Supported) return [Card(null, Muted("The WiiM Bar didn't report its home theater settings. Check that it's switched on and reachable."))];
                var cards = new List<Control> { SpeakersCard(barIp, state) };
                bool surrounds = Members(state, SurroundLeftChannel, SurroundRightChannel, SurroundBothChannel).Count > 0;
                bool heights = Members(state, HeightLeftChannel, HeightRightChannel, HeightBothChannel).Count > 0;
                if (surrounds && (levels.SurroundTv != null || levels.SurroundMusic != null)) cards.Add(SurroundAudioCard(barIp, levels));
                if (heights && levels.Height is double height) cards.Add(HeightAudioCard(barIp, height));
                if (surrounds && !state.Active) cards.Add(Card("Align your home theater", Muted("Enable Home Theater to use Surround Time Alignment.")));
                else if (surrounds && delays.Count > 0) cards.Add(AlignCard(barIp, barName, state, delays));
                return cards;
            }

            private Border SpeakersCard(string barIp, HomeTheaterState state)
            {
                var others = state.Devices.Where(d => d.Ip != barIp &&
                    (CanBeTheaterSpeaker(d) || state.Members.Any(m => SameUuid(m.Uuid, d.Uuid)))).ToList();
                var rows = new List<Control>
                {
                    new About("Use other WiiM devices as surround and height speakers for your WiiM Bar.")
                };
                if (state.Members.Count > 0)
                {
                    var toggle = new ToggleSwitch { IsChecked = state.Active };
                    toggle.IsCheckedChanged += async (_, _) => await SwitchAsync(barIp, toggle.IsChecked == true);
                    var row = ToggleRow("Enable Home Theater", toggle);
                    Described(row, "Turn the surround and height speakers on or off without removing them");
                    rows.Add(row);
                }
                if (others.Count == 0)
                {
                    rows.Add(Muted("None of your other devices can be a surround or height speaker. That needs a WiiM device whose firmware supports " +
                                   "home theater, other than a WiiM Bar or WiiM Sub."));
                    return Card("Speakers", [.. rows]);
                }

                string? Member(int channel) => state.Members.FirstOrDefault(m => m.Channel == channel)?.Uuid;
                string? surroundBoth = Member(SurroundBothChannel);
                string? heightBoth = Member(HeightBothChannel);
                ComboBox Picker(string? selected)
                {
                    var combo = new FitComboBox();
                    combo.Items.Add(ComboItem(string.Empty, "None"));
                    foreach (var d in others) combo.Items.Add(ComboItem(d.Uuid, d.Name));
                    int index = others.FindIndex(d => SameUuid(d.Uuid, selected ?? string.Empty));
                    combo.SelectedIndex = index >= 0 ? index + 1 : 0;
                    return combo;
                }
                var surroundLeft = Picker(surroundBoth ?? Member(SurroundLeftChannel));
                var surroundRight = Picker(surroundBoth ?? Member(SurroundRightChannel));
                var heightLeft = Picker(heightBoth ?? Member(HeightLeftChannel));
                var heightRight = Picker(heightBoth ?? Member(HeightRightChannel));
                var playsBoth = PlaysBothSides(others);
                LinkSpeakerSides(surroundLeft, surroundRight, playsBoth);
                LinkSpeakerSides(heightLeft, heightRight, playsBoth);
                const string SurroundTip = "An amp or streamer plays both surround channels, so picking it on one side fills in the other. A WiiM Sound plays one side only.";
                const string HeightTip = "Speakers above you, in front of you or behind you. An amp or streamer plays both height channels, so picking it on one side fills in the other.";
                foreach (var (label, box, tip) in new[]
                         {
                             ("Surround left", surroundLeft, SurroundTip), ("Surround right", surroundRight, SurroundTip),
                             ("Height left", heightLeft, HeightTip), ("Height right", heightRight, HeightTip)
                         })
                {
                    var row = LabeledRow(label, box);
                    Described(row, tip);
                    rows.Add(row);
                }

                if (state.NetworkType is { } networkType && state.Members.Count > 0)
                {
                    var connection = new FitComboBox();
                    connection.Items.Add(ComboItem(0, "Through your router"));
                    connection.Items.Add(ComboItem(1, "Directly to WiiM Bar"));
                    connection.SelectedIndex = networkType == 1 ? 1 : 0;
                    connection.SelectionChanged += async (_, _) =>
                    {
                        if ((connection.SelectedItem as ComboBoxItem)?.Tag is not int wanted || wanted == networkType) return;
                        await ChangeConnectionAsync(barIp, wanted);
                    };
                    var connectionRow = LabeledRow("Surround connection", connection);
                    Described(connectionRow, "Directly to WiiM Bar: the surround speakers connect to the Bar's own Wi-Fi instead of your router, which can make " +
                                                  "surround playback more reliable. Through your router: they stay on your home network. Needs the Bar's beta firmware. " +
                                                  "If the surround audio cuts out, try the other choice.");
                    rows.Add(connectionRow);
                }

                var apply = Pill("Apply", accent: true);
                apply.Click += async (_, _) =>
                {
                    HomeTheaterDevice? Device(string uuid) => others.FirstOrDefault(d => d.Uuid == uuid);
                    var members = new List<(HomeTheaterDevice, int)>();
                    foreach (var (pickedLeft, pickedRight, kind, leftChannel, rightChannel, bothChannel) in new[]
                             {
                                 (PickedDevice(surroundLeft), PickedDevice(surroundRight), "surround", SurroundLeftChannel, SurroundRightChannel, SurroundBothChannel),
                                 (PickedDevice(heightLeft), PickedDevice(heightRight), "height", HeightLeftChannel, HeightRightChannel, HeightBothChannel)
                             })
                    {
                        var (left, right) = CompleteSpeakerSides(pickedLeft, pickedRight, playsBoth);
                        if (left.Length > 0 && left == right)
                        {
                            if (Device(left) is { } single && IsSingleSpeaker(single.Project))
                            {
                                await Dialogs.MessageAsync(window,
                                    $"{single.Name} is a single speaker, so it can play {kind} left or right, but not both. Pick another device for the other side.", window._scale);
                                return;
                            }
                            if (Device(left) is { } both) members.Add((both, bothChannel));
                            continue;
                        }
                        if (Device(left) is { } leftDevice) members.Add((leftDevice, leftChannel));
                        if (Device(right) is { } rightDevice) members.Add((rightDevice, rightChannel));
                    }
                    if (members.Select(m => m.Item1.Uuid).Distinct().Count() != members.Count)
                    {
                        await Dialogs.MessageAsync(window, "A device can only have one role. Pick different devices for the surround and height speakers.", window._scale);
                        return;
                    }
                    await ChangeSpeakersAsync(barIp, members);
                };
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { apply } };
                if (state.Members.Count > 0)
                {
                    var remove = Pill("Remove");
                    ToolTip.SetTip(remove, "Stop using the surround and height speakers. The devices play on their own again.");
                    remove.Click += async (_, _) =>
                    {
                        if (await Dialogs.ConfirmAsync(window, "Remove the home theater? The surround and height devices play on their own again.", window._scale))
                            await ChangeSpeakersAsync(barIp, []);
                    };
                    buttons.Children.Insert(0, remove);
                }
                rows.Add(buttons);
                buttons.Children.Insert(0, new InfoIcon("Applying takes a few seconds. The surround and height devices stop what they're playing and follow the WiiM Bar."));
                return Card("Speakers", [.. rows]);
            }

            private static string LevelText(int halves) =>
                (halves / 2.0).ToString(halves % 2 == 0 ? "+0;-0;0" : "+0.0;-0.0;0", CultureInfo.CurrentCulture) + " dB";

            private Grid LevelRow(string label, double current, Func<double, Task<bool>> set)
            {
                int halves = (int)Math.Round(ClampLevel(current) * 2);
                var slider = AmpSlider((int)(ChannelLevelMin * 2), (int)(ChannelLevelMax * 2), halves, LevelText, true, out var row);
                slider.ValueCommitted += async (_, _) =>
                {
                    if (!await set(slider.Value / 2.0)) await Dialogs.MessageAsync(window, "The WiiM Bar didn't accept the change.", window._scale);
                };
                return LabeledRow(label, row);
            }

            private Border SurroundAudioCard(string barIp, BarLevels levels)
            {
                var rows = new List<Control> { new About("How loud the surround speakers play compared with the WiiM Bar.") };
                if (levels.SurroundTv is double tv) rows.Add(LevelRow("TV", tv, db => window._owner.SetSurroundLevelAsync(barIp, TvProfile, db)));
                if (levels.SurroundMusic is double music) rows.Add(LevelRow("Music", music, db => window._owner.SetSurroundLevelAsync(barIp, MusicProfile, db)));
                return Card("Surround audio", [.. rows]);
            }

            private Border HeightAudioCard(string barIp, double height) =>
                Card("Height audio", new About("How loud the height speakers play compared with the WiiM Bar."),
                    LevelRow("Height level", height, db => window._owner.SetHeightLevelAsync(barIp, db)));

            private Border AlignCard(string barIp, string barName, HomeTheaterState state, List<BarDelay> delays)
            {
                var rows = new List<Control>
                {
                    new About("Aligns your WiiM Bar and surrounds. Delay the speakers that are closer to you, so the sound from all of them reaches you at the same time.")
                };
                foreach (var delay in delays)
                {
                    string label = delay.Ip == barIp ? barName : $"{delay.Name} ({SurroundSide(state, delay)})";
                    rows.Add(LabeledRow(label, DelayBox(delay)));
                }
                return Card("Align your home theater", [.. rows]);
            }

            private static string SurroundSide(HomeTheaterState state, BarDelay delay)
            {
                var device = state.Devices.FirstOrDefault(d => d.Ip == delay.Ip);
                int? channel = device == null ? null : state.Members.FirstOrDefault(m => SameUuid(m.Uuid, device.Uuid))?.Channel;
                return channel switch
                {
                    SurroundLeftChannel => "surround left",
                    SurroundRightChannel => "surround right",
                    _ => "surrounds"
                };
            }

            private NumberBox DelayBox(BarDelay delay)
            {
                string Format(double ms) => (delay.Micro ? ms.ToString("0.00", CultureInfo.InvariantCulture) : Math.Round(ms).ToString(CultureInfo.InvariantCulture)) + " ms";
                double Nudge(double ms, int direction) => Math.Round(ms + (delay.Micro ? 0.01 : 1) * direction, 2);
                var box = new NumberBox(-SyncDelayLimitMs, SyncDelayLimitMs, Format, Nudge) { Value = delay.Ms, Width = FieldWidth };
                ToolTip.SetTip(box, $"From {-SyncDelayLimitMs:0} to {SyncDelayLimitMs:0} ms");
                box.ValueChanged += async (_, _) =>
                {
                    if (!await window._owner.SetSyncDelayAsync(delay.Ip, box.Value, delay.Micro))
                        await Dialogs.MessageAsync(window, "The device didn't accept the change.", window._scale);
                };
                return box;
            }

            private async Task SwitchAsync(string barIp, bool on)
            {
                if (_busy) return;
                _busy = true;
                _status.Text = on ? "Turning on…" : "Turning off…";
                bool ok;
                try { ok = await window._owner.SetHomeTheaterOnAsync(barIp, on); }
                finally { _busy = false; }
                if (!ok) await Dialogs.MessageAsync(window, "The WiiM Bar didn't accept the change. Check that all devices are switched on, then try again.", window._scale);
                await Task.Delay(TimeSpan.FromSeconds(2));
                await RefreshAsync();
                await window.RefreshMultiroomAsync();
            }

            private async Task ChangeSpeakersAsync(string barIp, List<(HomeTheaterDevice, int)> members)
            {
                if (_busy) return;
                _busy = true;
                SetRows(_body, [Card(null, Muted(members.Count == 0 ? "Removing the home theater…" : "Setting up the home theater…"))]);
                bool ok;
                try { ok = await window._owner.SetHomeTheaterAsync(barIp, members); }
                finally { _busy = false; }
                if (!ok)
                    await Dialogs.MessageAsync(window, members.Count == 0
                        ? "The WiiM Bar didn't remove the home theater. Try again, or check it in the WiiM Home app."
                        : "The home theater wasn't set up completely. Check that all devices are switched on, then try again.", window._scale);
                await RefreshAsync();
                await window.RefreshMultiroomAsync();
            }

            private async Task ChangeConnectionAsync(string barIp, int networkType)
            {
                if (_busy) return;
                _busy = true;
                SetRows(_body, [Card(null, Muted(networkType == 1
                    ? "Connecting your surround speakers directly to WiiM Bar. This may take up to one minute…"
                    : "Connecting your surround speakers through your router. This may take up to one minute…"))]);
                bool ok;
                try { ok = await window._owner.SetSurroundConnectionAsync(barIp, networkType); }
                finally { _busy = false; }
                if (!ok)
                    await Dialogs.MessageAsync(window, "The WiiM Bar didn't accept the change. Check that it's switched on and reachable, or change it in the WiiM Home app.", window._scale);
                await Task.Delay(TimeSpan.FromSeconds(3));
                await RefreshAsync();
                await window.RefreshMultiroomAsync();
            }
        }
    }
}
