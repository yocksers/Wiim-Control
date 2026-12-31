using Avalonia.Controls;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class OutputPage(SettingsWindow window)
        {
            private readonly ComboBox _cboOutputAmp = new FitComboBox();
            private readonly TextBlock _lblOutputStatus = Subtitle();
            private readonly StackPanel _outputRows = new();
            private readonly SemaphoreSlim _outputGate = new(1, 1);
            private int _outputVersion;

            public string? Ip => AmpOf(_cboOutputAmp);

            public void FillDevices() => window.FillAmpCombo(_cboOutputAmp);

            public bool ShowsDevice(string ip) => AmpOf(_cboOutputAmp) == ip;

            public Control Build()
            {
                ToolTip.SetTip(_cboOutputAmp, "The device whose output settings are shown");
                _cboOutputAmp.SelectionChanged += async (_, _) => { if (!window._loading) await RefreshOutputAsync(); };
                var refresh = Pill("Refresh");
                refresh.Click += async (_, _) => await RefreshOutputAsync();
                var page = window.Page("Output", _lblOutputStatus, [_cboOutputAmp, refresh], _outputRows);
                page.PropertyChanged += async (_, e) =>
                {
                    if (e.Property == IsVisibleProperty && page.IsVisible) await RefreshOutputAsync();
                };
                return page;
            }

            public async Task RefreshOutputAsync(bool quiet = false)
            {
                int version = ++_outputVersion;
                if (AmpOf(_cboOutputAmp) is not { } ip)
                {
                    SetRows(_outputRows, [Muted("Add a WiiM device on the Devices page first.")]);
                    return;
                }
                if (!quiet) _lblOutputStatus.Text = "Loading…";
                var page = await window._owner.GetOutputPageAsync(ip);
                if (version != _outputVersion) return;
                _lblOutputStatus.Text = page.Reachable ? string.Empty : "Not reachable";
                var cards = new List<Control>();
                if (!page.Reachable) cards.Add(Muted("Couldn't reach this device."));
                else
                {
                    if (page.Output is { } state)
                    {
                        cards.Add(BuildOutputListCard(ip, state));
                        cards.Add(BuildBluetoothCard(ip, state));
                        if (BuildOutputSettingsCard(ip, state) is { } settings) cards.Add(settings);
                    }
                    else if (page.OutputName is { } name) cards.Add(Card("Output", LabeledRow("Output", Info(name))));
                    if (page.FilterMode is { } mode && page.Filters.Count > 0) cards.Add(BuildDigitalFilterCard(ip, mode, page.Filters, page.Filter));
                    if (page.Optical != null || page.Coax != null) cards.Add(BuildDigitalResolutionCard(ip, page));
                    if (cards.Count == 0) cards.Add(Muted("This device has no output settings."));
                }
                SetRows(_outputRows, cards);
            }

            private Border BuildDigitalFilterCard(string ip, string mode, List<DigitalFilter> filters, int? current)
            {
                var combo = new FitComboBox();
                foreach (var f in filters) combo.Items.Add(ComboItem(f.Index, f.Name));
                combo.SelectedIndex = filters.FindIndex(f => f.Index == current);
                combo.SelectionChanged += async (_, _) =>
                {
                    if ((combo.SelectedItem as ComboBoxItem)?.Tag is int index && index != current)
                        await ChangeOutputAsync(() => window._owner.SetDigitalFilterAsync(ip, mode, index));
                };
                var row = LabeledRow("Digital filter", combo);
                ToolTip.SetTip(row, "How the device's DAC filters the sound");
                return Card("Digital filter", row);
            }

            private static string RateText(int rate) => (rate / 1000.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " kHz";

            private Border BuildDigitalResolutionCard(string ip, WiimControl.OutputPage page)
            {
                var rows = new List<Control>
                {
                    Muted("Fixed resolution: everything sent out of this output is converted to the chosen sample rate and bit depth, so the " +
                          "connected DAC or receiver always gets the same format. Off: the output follows the music, up to the chosen sample rate and bit depth.")
                };
                foreach (var (output, name, resolution) in new[] { (OpticalOut, "Optical", page.Optical), (CoaxOut, "Coaxial", page.Coax) })
                {
                    if (resolution is not { } current) continue;
                    var rate = new SteadyComboBox { Width = (FieldWidth - FieldGap) / 2 };
                    foreach (int r in DigitalOutRates.Append(current.Rate).Distinct().Order()) rate.Items.Add(ComboItem(r, RateText(r)));
                    rate.SelectedItem = rate.Items.OfType<ComboBoxItem>().First(i => i.Tag is int v && v == current.Rate);
                    var depth = new SteadyComboBox { Width = (FieldWidth - FieldGap) / 2 };
                    foreach (int b in DigitalOutBits.Append(current.Bits).Distinct().Order()) depth.Items.Add(ComboItem(b, $"{b}-bit"));
                    depth.SelectedItem = depth.Items.OfType<ComboBoxItem>().First(i => i.Tag is int v && v == current.Bits);
                    var fixedToggle = new ToggleSwitch { IsChecked = current.Fixed };
                    async Task Apply()
                    {
                        if ((rate.SelectedItem as ComboBoxItem)?.Tag is not int r || (depth.SelectedItem as ComboBoxItem)?.Tag is not int b) return;
                        bool fixedOn = fixedToggle.IsChecked == true;
                        if (r == current.Rate && b == current.Bits && fixedOn == current.Fixed) return;
                        await ChangeOutputAsync(() => window._owner.SetDigitalOutResolutionAsync(ip, output, r, b, fixedOn, page.DigitalJson));
                    }
                    rate.SelectionChanged += async (_, _) => await Apply();
                    depth.SelectionChanged += async (_, _) => await Apply();
                    fixedToggle.IsCheckedChanged += async (_, _) => await Apply();
                    var resolutionRow = LabeledRow($"{name} output resolution", new StackPanel
                    {
                        Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = FieldGap, Children = { rate, depth }
                    });
                    ToolTip.SetTip(resolutionRow, $"The sample rate and bit depth of the {name.ToLowerInvariant()} digital output");
                    rows.Add(resolutionRow);
                    rows.Add(ToggleRow($"Fixed {name.ToLowerInvariant()} resolution", fixedToggle));
                }
                return Card("Digital output resolution", [.. rows]);
            }

            private async Task ChangeOutputAsync(Func<Task<bool>> change)
            {
                await _outputGate.WaitAsync();
                bool ok;
                try
                {
                    _lblOutputStatus.Text = "Saving…";
                    ok = await change();
                }
                finally { _outputGate.Release(); }
                if (!ok) await Dialogs.MessageAsync(window, "The device didn't accept the change.", window._scale);
                if (_outputGate.CurrentCount == 0) return;
                await RefreshOutputAsync(quiet: true);
            }

            private Grid OutputToggle(string text, bool value, Func<bool, Task<bool>> apply)
            {
                var toggle = new ToggleSwitch { IsChecked = value };
                toggle.IsCheckedChanged += async (_, _) => await ChangeOutputAsync(() => apply(toggle.IsChecked == true));
                return ToggleRow(text, toggle);
            }
        }
    }
}
