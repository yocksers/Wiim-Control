using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class AmpPage
        {
            private static string FormatClock(TimeSpan time) => Invariant($"{time.Hours:00}:{time.Minutes:00}");

            private static TextBlock Selectable(string text) => new SelectableTextBlock
            {
                Text = text, Foreground = Palette.TextMuted, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center
            };

            private Border BuildDeviceCard(string ip, DeviceInfo info, AutoUpdate? autoUpdate, List<string>? formats)
            {
                var rows = new List<Control>();
                if (window._owner._knownDevices.FirstOrDefault(k => k.Ip == ip) is { Ip: not null } known && window._owner.AbilitiesOf(ip).RenameOnDevice)
                {
                    var rename = Pill("Rename");
                    rename.Margin = new Thickness(12, 0, 0, 0);
                    rename.IsEnabled = !window._owner.IsDeviceLocked(ip);
                    ToolTip.SetTip(rename, "Give this device a new name. The device keeps it, so the WiiM Home app, AirPlay and other apps show it too.");
                    rename.Click += async (_, _) =>
                    {
                        await window.RenameDeviceAsync(known);
                        await RefreshAmpAsync(quiet: true);
                    };
                    rows.Add(LabeledRow("Name", new StackPanel
                    {
                        Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { Info(known.Name), rename }
                    }));
                }
                rows.Add(LabeledRow("Model", Info(info.Model)));
                if (info.Colour.Length > 0) rows.Add(LabeledRow("Colour", Info(info.Colour)));
                rows.Add(LabeledRow("Firmware", Info(info.Firmware)));
                foreach (var (part, version) in info.Components ?? []) rows.Add(LabeledRow($"{part} firmware", Info(version)));
                if (info.Ssid.Length > 0) rows.Add(LabeledRow("Device's own Wi-Fi name (SSID)", Selectable(info.Ssid)));
                if (info.EthernetMac.Length > 0) rows.Add(LabeledRow("Ethernet MAC address", Selectable(info.EthernetMac)));
                if (info.BluetoothMac.Length > 0) rows.Add(LabeledRow("Bluetooth MAC address", Selectable(info.BluetoothMac)));
                if (info.Uuid.Length > 0) rows.Add(LabeledRow("UUID", Selectable(info.Uuid)));
                if (info.CpuTemperature is int cpu) rows.Add(LabeledRow("Processor temperature", Info($"{cpu} °C")));
                if (info.BoardTemperature is int board) rows.Add(LabeledRow("Board temperature", Info($"{board} °C")));
                if (formats is { Count: > 0 })
                {
                    var list = Info(string.Join("  ·  ", formats));
                    list.TextWrapping = TextWrapping.Wrap;
                    list.TextAlignment = TextAlignment.Right;
                    list.MaxWidth = WideFieldWidth;
                    rows.Add(LabeledRow("Supported audio formats", list));
                }
                var status = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                void ShowStatus(string text, bool available)
                {
                    status.Text = text;
                    status.Classes.Set("accent", available);
                    status.Classes.Set("muted", !available);
                }
                if (info.Update is { HasAmpUpdate: true } ampUpdate) ShowStatus($"{FirmwareUpdate.ShortVersion(ampUpdate.Available)} is available", true);
                else ShowStatus("Up to date", false);
                var advice = Muted(FirmwareUpdateAdvice);
                advice.IsVisible = info.Update != null;
                var check = Pill("Check now");
                ToolTip.SetTip(check, "Asks the device to look for new firmware now. Nothing is installed.");
                check.Click += async (_, _) =>
                {
                    check.IsEnabled = false;
                    ShowStatus("Checking…", false);
                    var result = await window._owner.CheckFirmwareNowAsync(ip);
                    check.IsEnabled = true;
                    if (result == null) ShowStatus("Couldn't check", false);
                    else if (result.Failed) ShowStatus("The check didn't succeed", false);
                    else if (result.HasUpdate) ShowStatus($"{FirmwareUpdate.ShortVersion(result.NewVersion)} is available", true);
                    else ShowStatus("Up to date", false);
                    advice.IsVisible = result?.HasUpdate == true || window._owner.FirmwareUpdateFor(ip) != null;
                };
                rows.Add(LabeledRow("Firmware update", new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { status, check }
                }));
                if (info.Update is { HasRemoteUpdate: true } remoteUpdate)
                    rows.Add(LabeledRow("Remote control update", new TextBlock
                    {
                        Text = remoteUpdate.RemoteAvailable == "new" ? "Available" : $"{remoteUpdate.RemoteAvailable} is available", Classes = { "accent" },
                        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center
                    }));
                rows.Add(advice);
                if (autoUpdate is { } auto)
                {
                    var choices = new List<(int Value, string Label)> { (0, "On") };
                    choices.AddRange(AutoUpdatePauseMonths.Select(m => (m, $"Paused for {m} months")));
                    if (!choices.Any(c => c.Value == auto.Months)) choices.Add((auto.Months, auto.Months < 0 ? "Off" : $"Paused for {auto.Months} months"));
                    var autoRow = AmpChoice("Automatic updates", choices, auto.Months, months => window._owner.SetAutoUpdateAsync(ip, months));
                    ToolTip.SetTip(autoRow, "Whether the device installs firmware updates by itself, or pauses them for a while");
                    rows.Add(autoRow);
                    if (auto.Months > 0 && auto.PausedUntil is { } until)
                        rows.Add(Muted($"Automatic updates are paused until {until:d}. No periodic updates are installed before then."));
                }
                var restore = Pill("Restore");
                restore.Click += async (_, _) => await RestoreFactoryAsync(ip);
                rows.Add(LabeledRow("Restore factory settings", restore));
                if (DevicePictures.Load(info.Project, info.Model, info.Color) is not { } picture) return Card(null, rows.ToArray());
                var image = new Image
                {
                    Source = picture, Height = 110, MaxWidth = 220, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 0, 0, 6)
                };
                ToolTip.SetTip(image, info.Model);
                return Card(null, [image, .. rows]);
            }

            private async Task RestartDeviceAsync(string ip)
            {
                string name = window._owner._knownDevices.FirstOrDefault(d => d.Ip == ip).Name ?? ip;
                if (!await Dialogs.ConfirmAsync(window, $"Restart {name}? It stops playing and is back after about a minute.", window._scale)) return;
                string message = await window._owner.RestartDeviceAsync(ip) switch
                {
                    true => $"{name} is restarting. It's back after about a minute.",
                    false => "The device didn't accept the request.",
                    null => $"Couldn't reach {name}. Check that it's switched on and connected to the network."
                };
                await Dialogs.MessageAsync(window, message, window._scale);
            }

            private async Task RestoreFactoryAsync(string ip)
            {
                string name = window._owner._knownDevices.FirstOrDefault(d => d.Ip == ip).Name ?? ip;
                if (!await Dialogs.ConfirmAsync(window,
                        $"Restore {name} to its factory settings?\n\nThis erases all its settings, including its Wi-Fi connection, presets, EQ presets, " +
                        "RoomFit profiles and name. Afterwards you have to set it up again in the WiiM Home app.", window._scale)) return;
                int choice = await Dialogs.ButtonsAsync(window,
                    $"Are you sure? {name} disconnects from your network and has to be set up again in the WiiM Home app. " +
                    "Tip: back up its presets on the General page first.", window._scale, "Cancel", "Restore factory settings");
                if (choice != 1) return;
                if (await window._owner.RestoreFactorySettingsAsync(ip))
                    await Dialogs.MessageAsync(window, $"{name} is restoring its factory settings and restarts. Set it up again in the WiiM Home app.", window._scale);
                else
                    await Dialogs.MessageAsync(window, "The device didn't accept the request.", window._scale);
            }

            private static readonly int[] StandbySeconds = [30, 120, 300, 600, 900, 1200, 1800, 2700, 3600, 5400, 7200, 14400];

            private Border BuildStandbyCard(string ip, int seconds)
            {
                var combo = new ComboBox { Width = FieldWidth };
                var choices = StandbySeconds.ToList();
                if (!choices.Contains(seconds)) choices.Add(seconds);
                choices.Sort();
                foreach (int s in choices)
                    combo.Items.Add(ComboItem(s, s % 3600 == 0 && s >= 3600 ? (s == 3600 ? "1 hour" : $"{s / 3600} hours")
                        : s % 60 == 0 ? $"{s / 60} minutes" : $"{s} seconds"));
                combo.SelectedIndex = choices.IndexOf(seconds);
                combo.SelectionChanged += async (_, _) =>
                {
                    if ((combo.SelectedItem as ComboBoxItem)?.Tag is int value && value != seconds)
                        await ChangeAmpAsync(() => window._owner.SetStandbyAsync(ip, value));
                };
                return Card("Standby", LabeledRow("Go to standby after nothing has played for", combo));
            }

            private List<Control> IpConfigRows(string ip, NetworkInfo net)
            {
                if (net.IpConfig is not { } config) return [];
                var addressBox = new TextBox { Width = FieldWidth, Text = config.Address, Watermark = "10.0.0.53" };
                var maskBox = new TextBox { Width = FieldWidth, Text = MaskOfPrefix(config.Prefix), Watermark = "255.255.255.0" };
                string router = config.Gateway.Length > 0 ? config.Gateway : GuessRouter(net.Ip, config.Prefix);
                var routerBox = new TextBox { Width = FieldWidth, Text = router, Watermark = "10.0.0.1" };
                var dnsBox = new TextBox { Width = FieldWidth, Text = config.Dns.Length > 0 ? config.Dns : DefaultDns, Watermark = DefaultDns };
                var save = Pill("Save", accent: true);
                var manualRows = new StackPanel
                {
                    IsVisible = config.Manual,
                    Children =
                    {
                        LabeledRow("Fixed IP address", addressBox), LabeledRow("Subnet mask", maskBox),
                        LabeledRow("Router", routerBox), LabeledRow("DNS server", dnsBox), LabeledRow(string.Empty, save)
                    }
                };
                var mode = SegmentSwitch([(0, "Automatic"), (1, "Manual")], config.Manual ? 1 : 0, FieldWidth, async value =>
                {
                    manualRows.IsVisible = value == 1;
                    if (value == 0 && config.Manual) await SwitchToAutomaticIpAsync(ip, net.Wired);
                });
                var modeRow = LabeledRow("IP settings", mode);
                ToolTip.SetTip(modeRow, "Automatic lets the router give the device its address. Manual gives it a fixed address you choose.");
                save.Click += async (_, _) =>
                {
                    string address = addressBox.Text?.Trim() ?? string.Empty, mask = maskBox.Text?.Trim() ?? string.Empty;
                    string gateway = routerBox.Text?.Trim() ?? string.Empty, dns = dnsBox.Text?.Trim() ?? string.Empty;
                    if (ManualIpProblem(address, mask, gateway, dns) is { } problem)
                    {
                        await Dialogs.MessageAsync(window, problem, window._scale);
                        return;
                    }
                    if (!await Dialogs.ConfirmAsync(window, $"Give the device the fixed address {address}? It reconnects to the network, which takes up to a " +
                            "minute. If the address is wrong for your network, the device can only be reached again after a reset or through the WiiM Home app.",
                            window._scale)) return;
                    manualRows.IsEnabled = false;
                    window._lblAmpStatus.Text = $"Moving the device to {address}…";
                    bool ok = await window._owner.SetManualIpAsync(ip, net.Wired, address, PrefixOfMask(mask) ?? config.Prefix, gateway, dns);
                    window._lblAmpStatus.Text = string.Empty;
                    await Dialogs.MessageAsync(window, ok
                        ? $"The device now uses the fixed address {address}."
                        : $"The device didn't answer at {address}. Check the address, or set it back to Automatic in the WiiM Home app.", window._scale);
                    window.LoadFromOwner();
                    await RefreshAmpAsync(quiet: true);
                };
                return [modeRow, manualRows];
            }

            private const string DefaultDns = "8.8.8.8";

            private static readonly (string Name, string Address)[] SuggestedDns =
                [("Router (default)", ""), ("Google (8.8.8.8)", "8.8.8.8"), ("Cloudflare (1.1.1.1)", "1.1.1.1"), ("Quad9 (9.9.9.9)", "9.9.9.9")];

            private const string OtherDns = "other";

            private List<Control> DnsRows(string ip, bool automatic, string preferred)
            {
                var server = new ComboBox { Width = FieldWidth };
                foreach (var (name, address) in SuggestedDns) server.Items.Add(ComboItem(address, name));
                server.Items.Add(ComboItem(OtherDns, "Other"));
                int known = Array.FindIndex(SuggestedDns, s => s.Address == preferred);
                server.SelectedIndex = known >= 0 ? known : SuggestedDns.Length;
                var otherBox = new TextBox { Width = FieldWidth, Text = known >= 0 ? string.Empty : preferred, Watermark = "1.1.1.1" };
                var otherRow = LabeledRow("DNS server address", otherBox);
                otherRow.IsVisible = known < 0;
                server.SelectionChanged += (_, _) => otherRow.IsVisible = (server.SelectedItem as ComboBoxItem)?.Tag is OtherDns;
                var save = Pill("Save", accent: true);
                var manualRows = new StackPanel
                {
                    IsVisible = !automatic,
                    Children = { LabeledRow("DNS server", server), otherRow, LabeledRow(string.Empty, save) }
                };
                save.Click += async (_, _) =>
                {
                    string value = (server.SelectedItem as ComboBoxItem)?.Tag is string tag && tag != OtherDns ? tag : otherBox.Text?.Trim() ?? string.Empty;
                    if ((server.SelectedItem as ComboBoxItem)?.Tag is OtherDns &&
                        (!System.Net.IPAddress.TryParse(value, out var address) || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
                         value.Count(c => c == '.') != 3))
                    {
                        await Dialogs.MessageAsync(window, "Enter an IPv4 address such as 1.1.1.1 or 8.8.8.8.", window._scale);
                        return;
                    }
                    await ChangeAmpAsync(() => window._owner.SetManualDnsAsync(ip, value));
                };
                var mode = SegmentSwitch([(0, "Automatic"), (1, "Manual")], automatic ? 0 : 1, FieldWidth, async value =>
                {
                    manualRows.IsVisible = value == 1;
                    if (value == 0 && !automatic) await ChangeAmpAsync(() => window._owner.SetAutomaticDnsAsync(ip));
                });
                var modeRow = LabeledRow("DNS", mode);
                ToolTip.SetTip(modeRow, "Automatic lets the device pick the DNS server itself. Manual uses the DNS server you choose.");
                return [modeRow, manualRows];
            }

            private static string GuessRouter(string address, int prefix)
            {
                var parts = address.Split('.');
                return parts.Length == 4 && prefix == 24 ? $"{parts[0]}.{parts[1]}.{parts[2]}.1" : string.Empty;
            }

            private async Task SwitchToAutomaticIpAsync(string ip, bool wired)
            {
                if (!await Dialogs.ConfirmAsync(window, "Let the router give the device its address again? It reconnects to the network and may get a " +
                        "different address. Wiim Control looks for it afterwards, which can take up to a minute.", window._scale))
                {
                    await RefreshAmpAsync(quiet: true);
                    return;
                }
                window._lblAmpStatus.Text = "Switching to an automatic address…";
                string? found = await window._owner.SetAutomaticIpAsync(ip, wired);
                window._lblAmpStatus.Text = string.Empty;
                await Dialogs.MessageAsync(window, found != null
                    ? $"The device now gets its address automatically and is at {found}."
                    : "Couldn't find the device after the change. Use Discover on the Devices page to look for it again.", window._scale);
                window.LoadFromOwner();
                await RefreshAmpAsync(quiet: true);
            }

            private Border BuildNetworkCard(string ip, NetworkInfo net)
            {
                var rows = new List<Control>();
                if (net.Wired)
                {
                    rows.Add(LabeledRow("Connection", Info("Ethernet")));
                    if (net.Internet is bool online) rows.Add(LabeledRow("Internet", Info(online ? "Connected" : "Not connected")));
                    rows.Add(LabeledRow("IP address", Selectable(net.Ip)));
                    rows.AddRange(IpConfigRows(ip, net));
                    if (net.WifiMac.Length > 0) rows.Add(LabeledRow("Wi-Fi MAC address", Selectable(net.WifiMac)));
                }
                else
                {
                    rows.Add(LabeledRow("Wi-Fi network", Info(net.WifiName)));
                    if (net.Internet is bool online) rows.Add(LabeledRow("Internet", Info(online ? "Connected" : "Not connected")));
                    rows.Add(LabeledRow("IP address", Selectable(net.Ip)));
                    rows.AddRange(IpConfigRows(ip, net));
                    if (net.Rssi is int rssi)
                    {
                        var strength = new TextBlock
                        {
                            Text = $"{SignalName(rssi)} ({rssi} dBm)", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                            Foreground = rssi >= -67 ? new SolidColorBrush(Color.Parse("#4CC27A")) : rssi >= -75 ? Palette.TextMuted : new SolidColorBrush(Color.Parse("#E0A040"))
                        };
                        rows.Add(LabeledRow("Wi-Fi strength", strength));
                    }
                    if (net.Snr is int snr) rows.Add(LabeledRow("Signal-to-noise ratio", Info($"{snr} dB")));
                    if (net.Noise is int noise)
                    {
                        var noiseRow = LabeledRow("Wi-Fi noise", Info($"{noise} dBm"));
                        ToolTip.SetTip(noiseRow, "The background radio noise the device hears. Lower (more negative) is better.");
                        rows.Add(noiseRow);
                    }
                    if (net.Frequency is int freq)
                        rows.Add(LabeledRow("Band", Info((freq >= 5000 ? "5 GHz" : "2.4 GHz") + (net.Channel is int ch && ch > 0 ? $", channel {ch}" : ""))));
                    if (net.TxRate is int rate) rows.Add(LabeledRow("Transfer rate", Info($"{rate} Mbit/s")));
                    if (net.ApMac.Length > 0) rows.Add(LabeledRow("Router (access point) MAC", Selectable(net.ApMac)));
                    if (net.WifiMac.Length > 0) rows.Add(LabeledRow("Wi-Fi MAC address", Selectable(net.WifiMac)));
                    if (net.FiveGhzOnly is bool fiveOnly)
                        rows.Add(AmpToggle("5 GHz only", fiveOnly, async on =>
                        {
                            if (on && net.Frequency is int f && f < 5000 &&
                                !await Dialogs.ConfirmAsync(window, "The device is connected on 2.4 GHz now. With 5 GHz only it may lose its Wi-Fi connection " +
                                                                 "if your router has no 5 GHz network. Continue?", window._scale)) return true;
                            return await window._owner.SetFiveGhzOnlyAsync(ip, on);
                        }));
                    if (net.Roaming is bool roaming)
                        rows.Add(AmpToggle("Wi-Fi roaming (switch to a stronger access point)", roaming, on => window._owner.SetWifiRoamingAsync(ip, on)));
                }
                if (net.Ipv6 is bool ipv6) rows.Add(AmpToggle("IPv6", ipv6, on => window._owner.SetIpv6Async(ip, on)));
                if (net.AutomaticDns is bool automaticDns && net.PreferredDns is { } preferred) rows.AddRange(DnsRows(ip, automaticDns, preferred));
                else if (net.PreferredDns is { } dns)
                {
                    var box = new TextBox { Width = 160, Text = dns, Watermark = "Automatic" };
                    var save = Pill("Set");
                    save.Click += async (_, _) =>
                    {
                        string value = box.Text?.Trim() ?? string.Empty;
                        if (value.Length > 0 && (!System.Net.IPAddress.TryParse(value, out var address) ||
                                                 address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork))
                        {
                            await Dialogs.MessageAsync(window, "Enter an IPv4 address such as 1.1.1.1 or 8.8.8.8, or leave the field empty for automatic.", window._scale);
                            return;
                        }
                        await ChangeAmpAsync(() => window._owner.SetPreferredDnsAsync(ip, value));
                    };
                    rows.Add(LabeledRow("Preferred DNS server", new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 8, Children = { box, save }
                    }));
                }
                rows.Add(Muted("Changing these can make the device reconnect to the network for a moment."));
                return Card("Network", rows.ToArray());
            }

            private static string TriggerName(string trigger) => trigger switch
            {
                "EveryDay" => "every day",
                "Once" => "once",
                "EveryWeek" or "Week" => "every week",
                "EveryMonth" or "Month" => "every month",
                _ => trigger
            };

            private Border BuildAlarmsCard(string ip, List<AlarmInfo> alarms)
            {
                var rows = new List<Control>
                {
                    Muted("An alarm starts playing a web address, such as an internet radio stream, every day at the chosen time. " +
                          "Alarms made in the WiiM Home app are shown here too.")
                };
                foreach (var alarm in alarms) rows.Add(BuildAlarmRow(ip, alarm));
                return Card("Alarms", rows.ToArray());
            }

            private void ShowStationMenu(Control anchor, Action<RadioStation> chosen)
            {
                var choices = new List<DropdownChoice>();
                void Add(string header, IEnumerable<RadioStation> stations)
                {
                    var list = stations.ToList();
                    if (list.Count == 0) return;
                    choices.Add(DropdownHeading(header));
                    choices.AddRange(list.Select(station => DropdownAction(station.Name, () =>
                    {
                        chosen(station);
                        return Task.CompletedTask;
                    })));
                }
                Add("Favourites", window._owner.RadioFavorites.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase));
                Add("Recently played", window._owner.Recent.Where(r => r.Station != null).Select(r => r.Station!).Where(s => !window._owner.IsRadioFavorite(s)).Take(8));
                Add("Radio Paradise", RadioDirectory.RadioParadise);
                window.ShowDropdown(anchor, choices);
            }

            private Control BuildAlarmRow(string ip, AlarmInfo alarm)
            {
                bool daily = alarm.Trigger.Equals("EveryDay", StringComparison.OrdinalIgnoreCase);
                TimeSpan? local = alarm.TimeUtc is { } utc ? UtcToLocalTime(utc) : null;
                string clock = local is { } t ? FormatClock(t) : string.Empty;
                string status = !alarm.Enabled ? "Off"
                    : daily ? $"On, every day at {clock}"
                    : $"On, {TriggerName(alarm.Trigger)} at {clock} (made in the WiiM Home app)";

                var heading = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 10,
                    Children = { new TextBlock { Text = $"Alarm {alarm.Slot + 1}" }, new TextBlock { Text = status, Classes = { "muted" } } }
                };
                var time = new TextBox { Width = 80, Text = alarm.Enabled && daily && clock.Length > 0 ? clock : "07:00", Watermark = "07:00" };
                var url = new TextBox
                {
                    Text = alarm.Enabled && daily ? alarm.Path : string.Empty, Watermark = "Stream address, for example https://…",
                    Margin = new Thickness(8, 0)
                };
                var station = Pill("Station ▾");
                station.Margin = new Thickness(0, 0, 8, 0);
                ToolTip.SetTip(station, "Pick one of your radio favourites or a Radio Paradise channel");
                station.Click += (_, _) => ShowStationMenu(station, chosen => url.Text = chosen.Url);
                var save = Pill(alarm.Enabled ? "Save" : "Turn on");
                var remove = Pill("Turn off");
                remove.IsEnabled = alarm.Enabled;
                remove.Margin = new Thickness(8, 0, 0, 0);

                save.Click += async (_, _) =>
                {
                    string text = time.Text?.Trim().Replace('.', ':') ?? string.Empty;
                    if (!TimeSpan.TryParseExact(text, [@"h\:mm", @"hh\:mm"], CultureInfo.InvariantCulture, out var alarmTime) || alarmTime.TotalHours >= 24)
                    {
                        await Dialogs.MessageAsync(window, "Please enter the time as hours and minutes, for example 07:30.", window._scale);
                        return;
                    }
                    string address = url.Text?.Trim() ?? string.Empty;
                    if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https") ||
                        address.Contains(' ') || address.Length > 250)
                    {
                        await Dialogs.MessageAsync(window, "Please enter a web address that starts with http:// or https://, for example an internet radio stream.", window._scale);
                        return;
                    }
                    if (alarm.Enabled && !daily &&
                        !await Dialogs.ConfirmAsync(window, $"Alarm {alarm.Slot + 1} was made in the WiiM Home app. Replace it with this daily alarm?", window._scale)) return;
                    await ChangeAmpAsync(() => window._owner.SetDailyAlarmAsync(ip, alarm.Slot, alarmTime, address));
                };
                remove.Click += async (_, _) =>
                {
                    if (!await Dialogs.ConfirmAsync(window, $"Turn off alarm {alarm.Slot + 1}? This removes it from the device.", window._scale)) return;
                    await ChangeAmpAsync(() => window._owner.ClearAlarmAsync(ip, alarm.Slot));
                };

                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto"), Margin = new Thickness(0, 6, 0, 0) };
                row.Children.Add(time);
                Grid.SetColumn(url, 1);
                row.Children.Add(url);
                Grid.SetColumn(station, 2);
                row.Children.Add(station);
                Grid.SetColumn(save, 3);
                row.Children.Add(save);
                Grid.SetColumn(remove, 4);
                row.Children.Add(remove);
                return new StackPanel { Margin = new Thickness(0, 8, 0, 4), Children = { heading, row } };
            }
        }
    }
}
