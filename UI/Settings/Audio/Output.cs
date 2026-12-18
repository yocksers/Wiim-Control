using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class OutputPage
        {
            private Control OutputLevelRows(string ip, OutputLevel level)
            {
                var combo = new ComboBox { Width = WideFieldWidth };
                foreach (var choice in level.Choices) combo.Items.Add(ComboItem(choice, MillivoltsText(choice.Millivolts)));
                var current = level.Choices.FirstOrDefault(c => c.Index == level.Current);
                if (current == null) combo.Items.Insert(0, ComboItem(string.Empty, "Unknown"));
                combo.SelectedIndex = current == null ? 0 : level.Choices.IndexOf(current);
                string name = OutputLevelName(level.Mode);
                combo.SelectionChanged += async (_, _) =>
                {
                    if ((combo.SelectedItem as ComboBoxItem)?.Tag is not OutputLevelChoice choice || choice == current) return;
                    if (current == null || choice.Millivolts > current.Millivolts)
                    {
                        string what = level.Mode == HeadphoneOutputMode ? "headphones" : "amplifier or active speakers";
                        if (!await Dialogs.ConfirmAsync(window,
                                $"Setting the {name.ToLowerInvariant()} to {MillivoltsText(choice.Millivolts)} makes the sound going to your {what} " +
                                "louder. Turn their volume down first if you're not sure. Change it?", window._scale))
                        {
                            await RefreshOutputAsync(quiet: true);
                            return;
                        }
                    }
                    await ChangeOutputAsync(() => window._owner.SetOutputLevelAsync(ip, level, choice.Index));
                };
                var row = LabeledRow(name, combo);
                ToolTip.SetTip(row, level.Mode == HeadphoneOutputMode
                    ? "How strong the signal from the headphone output is. Choose a lower level for sensitive headphones."
                    : "How strong the signal from the line out is. Match it to the input of your amplifier or active speakers: 2 Vrms is the " +
                      "usual full line level, lower levels suit inputs that distort or are too loud.");
                if (level.Mode == HeadphoneOutputMode) return row;
                var note = new TextBlock
                {
                    Text = "If you hear some noise and distortion from your audio system, please select a lower level to resolve it.",
                    Classes = { "muted", "small" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap
                };
                return new StackPanel { Spacing = 4, Children = { row, note } };
            }

            private Border? BuildOutputSettingsCard(string ip, OutputState state)
            {
                var rows = new List<Control>();
                foreach (var level in state.Levels ?? []) rows.Add(OutputLevelRows(ip, level));

                if (state.Usb is { } usb)
                {
                    var rates = usb.Rates.Contains(usb.Rate) ? usb.Rates : [.. usb.Rates, usb.Rate];
                    var bitsList = usb.Bits.Contains(usb.BitDepth) ? usb.Bits : [.. usb.Bits, usb.BitDepth];
                    var rate = new ComboBox { Width = (WideFieldWidth - FieldGap) / 2 };
                    foreach (int r in rates) rate.Items.Add(ComboItem(r, (r / 1000.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " kHz"));
                    rate.SelectedIndex = rates.IndexOf(usb.Rate);
                    var depth = new ComboBox { Width = (WideFieldWidth - FieldGap) / 2 };
                    foreach (int b in bitsList) depth.Items.Add(ComboItem(b, $"{b}-bit"));
                    depth.SelectedIndex = bitsList.IndexOf(usb.BitDepth);
                    async Task Apply()
                    {
                        if ((rate.SelectedItem as ComboBoxItem)?.Tag is int r && (depth.SelectedItem as ComboBoxItem)?.Tag is int b && (r != usb.Rate || b != usb.BitDepth))
                            await ChangeOutputAsync(() => window._owner.SetUsbResolutionAsync(ip, r, b));
                    }
                    rate.SelectionChanged += async (_, _) => await Apply();
                    depth.SelectionChanged += async (_, _) => await Apply();
                    var usbRow = LabeledRow("USB output resolution", new StackPanel { Orientation = Orientation.Horizontal, Spacing = FieldGap, Children = { rate, depth } });
                    ToolTip.SetTip(usbRow, "The highest sample rate and bit depth sent to the USB DAC. The choices are what the DAC reports it supports.");
                    rows.Add(usbRow);
                }

                if (state.LineOut is { } lineOut)
                {
                    var simultaneous = OutputToggle("Simultaneous line out", lineOut.Enabled, on => window._owner.SetSimultaneousLineOutAsync(ip, lineOut.Mode, on));
                    ToolTip.SetTip(simultaneous, "Also plays the sound on the line out. The audio format then stays fixed to match the digital output.");
                    rows.Add(simultaneous);
                }
                if (state.SwitchDelay is int switchDelay)
                {
                    var slider = AmpSlider(0, Math.Max(1000, switchDelay), switchDelay, v => $"{v} ms", false, out var sliderRow);
                    slider.ValueCommitted += async (_, _) => await ChangeOutputAsync(() => window._owner.SetSwitchDelayAsync(ip, slider.Value));
                    var delayRow = LabeledRow("Sample rate switch latency", sliderRow);
                    ToolTip.SetTip(delayRow, "A short pause when the sample rate changes, which prevents a pop on some DACs");
                    rows.Add(delayRow);
                }

                if (state.CastOut)
                {
                    var profile = new ComboBox { Width = WideFieldWidth };
                    foreach (var p in CastProfiles) profile.Items.Add(ComboItem(p, p.Name));
                    profile.SelectedIndex = Array.FindIndex(CastProfiles, p => p.Key == state.CastProfileKey);
                    ToolTip.SetTip(profile, "The format the sound is sent to the DLNA speaker in. It's used the next time casting starts.");
                    profile.SelectionChanged += async (_, _) =>
                    {
                        if ((profile.SelectedItem as ComboBoxItem)?.Tag is CastProfile chosen && chosen.Key != state.CastProfileKey)
                            await ChangeOutputAsync(() => window._owner.SetCastProfileAsync(ip, chosen));
                    };
                    rows.Add(LabeledRow("DLNA transcoding", profile));
                    var latency = new ComboBox { Width = WideFieldWidth };
                    foreach (var (ms, name) in CastLatencies) latency.Items.Add(ComboItem(ms, name));
                    latency.SelectedIndex = Array.FindIndex(CastLatencies, l => l.Milliseconds == state.CastLatency);
                    ToolTip.SetTip(latency, "Higher latency gives fewer interruptions, but the sound starts later");
                    latency.SelectionChanged += async (_, _) =>
                    {
                        if ((latency.SelectedItem as ComboBoxItem)?.Tag is int ms && ms != state.CastLatency)
                            await ChangeOutputAsync(() => window._owner.SetCastLatencyAsync(ip, ms));
                    };
                    rows.Add(LabeledRow("DLNA latency", latency));
                }
                return rows.Count == 0 ? null : Card("Output settings", rows.ToArray());
            }

            private async Task ChooseCastReceiversAsync(string ip)
            {
                var status = new TextBlock
                {
                    Text = "Looking for DLNA speakers… This can take a little while.", Classes = { "muted" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap
                };
                var list = new StackPanel { Spacing = 6 };
                var content = new StackPanel
                {
                    Spacing = 10, Width = 440,
                    Children = { new TextBlock { Text = "DLNA out", Classes = { "heading" } }, status, new ScrollViewer { Content = list, MaxHeight = 320 } }
                };
                var boxes = new Dictionary<string, CheckBox>();
                var original = new Dictionary<string, bool>();
                void Show(List<CastReceiver> receivers)
                {
                    foreach (var receiver in receivers)
                    {
                        if (boxes.ContainsKey(receiver.Id)) continue;
                        original[receiver.Id] = receiver.Selected;
                        var box = new CheckBox { Content = receiver.Name, IsChecked = receiver.Selected };
                        boxes[receiver.Id] = box;
                        list.Children.Add(box);
                    }
                    status.Text = boxes.Count == 0
                        ? "Looking for DLNA speakers… This can take a little while."
                        : "Tick the speakers to send the sound to. Untick all to switch DLNA out off.";
                }
                using var cancel = new CancellationTokenSource();
                if (await window._owner.GetCastReceiversAsync(ip) is { } known) Show(known);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var found = await window._owner.FindCastReceiversAsync(ip, r => Dispatcher.UIThread.Post(() => Show(r)), cancel.Token);
                        if (found.Count == 0)
                            Dispatcher.UIThread.Post(() => { if (boxes.Count == 0) status.Text = "No DLNA speakers found. Check that they're switched on."; });
                    }
                    catch (OperationCanceledException) { }
                });
                bool ok = await Dialogs.ChooseAsync(window, content, "Save", window._scale);
                cancel.Cancel();
                if (!ok) return;
                var changes = boxes.Where(b => (b.Value.IsChecked == true) != original[b.Key]).Select(b => (Id: b.Key, On: b.Value.IsChecked == true)).ToList();
                if (changes.Count == 0) return;
                await ChangeOutputAsync(async () =>
                {
                    bool all = true;
                    foreach (var (id, on) in changes.OrderByDescending(c => c.On)) all &= await window._owner.SetCastReceiverAsync(ip, id, on);
                    return all;
                });
            }
        }
    }
}
