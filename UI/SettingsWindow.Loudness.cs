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
        private LoudnessPage? _loudnessView;

        internal void OnLoudnessChanged(string ip) => _loudnessView?.OnLoudnessChanged(ip);

        private sealed class LoudnessPage(SettingsWindow window)
        {
            private static readonly int[] PreviewVolumes = [5, 10, 20, 30, 40];
            private readonly ComboBox _cboDevice = new() { Width = DevicePickerWidth };
            private readonly TextBlock _status = Subtitle();
            private readonly ToggleSwitch _chkOn = new();
            private readonly ComboBox _cboBass = new() { Width = 120 };
            private readonly ComboBox _cboTreble = new() { Width = 120 };
            private readonly TextBlock _effect = new() { TextWrapping = TextWrapping.Wrap, Classes = { "accent" }, Margin = new Thickness(0, 8, 0, 0) };
            private readonly TextBlock _preview = new() { TextWrapping = TextWrapping.Wrap, Classes = { "muted", "small" }, Margin = new Thickness(0, 6, 0, 0) };
            private LevelSlider? _reference;
            private LevelSlider? _strength;
            private Control? _settingsRows;
            private bool _filling;
            private readonly Button _accept = Pill("I understand", accent: true);
            private readonly TextBlock _accepted = new() { Text = "You've accepted this. Loudness can be turned on below.", Classes = { "accent" }, TextWrapping = TextWrapping.Wrap };

            private string? Ip => AmpOf(_cboDevice);

            public Control Build()
            {
                window._loudnessView = this;
                _reference = AmpSlider(LoudnessMinReference, 100, LoudnessSettings.Default.Reference, v => $"Volume {v}", false, out var referenceRow);
                _strength = AmpSlider(LoudnessMinStrength, LoudnessMaxStrength, LoudnessSettings.Default.Strength, v => $"{v} %", false, out var strengthRow);
                for (int band = 1; band <= PeqBandCount; band++)
                {
                    _cboBass.Items.Add(ComboItem(band, $"Band {band}"));
                    _cboTreble.Items.Add(ComboItem(band, $"Band {band}"));
                }
                ToolTip.SetTip(_reference, "The volume where music already sounds balanced. Below it, loudness adds bass and treble.");
                ToolTip.SetTip(_strength, "How much bass and treble to add. 100 % follows the equal-loudness curves.");
                ToolTip.SetTip(_cboBass, $"The PEQ band used for the bass shelf at {LoudnessBassFrequency:0} Hz");
                ToolTip.SetTip(_cboTreble, $"The PEQ band used for the treble shelf at {LoudnessTrebleFrequency / 1000:0} kHz");

                _chkOn.IsCheckedChanged += (_, _) => Save();
                _accept.Click += (_, _) =>
                {
                    window._owner.LoudnessAccepted = true;
                    ShowAccepted();
                };
                ShowAccepted();
                _reference.ValueChanged += (_, _) => { ShowPreview(); Save(); };
                _strength.ValueChanged += (_, _) => { ShowPreview(); Save(); };
                _cboBass.SelectionChanged += (_, _) => Save();
                _cboTreble.SelectionChanged += (_, _) => Save();
                _cboDevice.SelectionChanged += (_, _) => Load();

                _settingsRows = new StackPanel
                {
                    Children =
                    {
                        LabeledRow("Reference volume", referenceRow),
                        LabeledRow("Strength", strengthRow),
                        LabeledRow("Bass shelf uses PEQ", _cboBass),
                        LabeledRow("Treble shelf uses PEQ", _cboTreble),
                        _preview
                    }
                };
                var body = new StackPanel
                {
                    Children =
                    {
                        Card("Warning",
                            new TextBlock { Text = "This feature is experimental!", FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) },
                            Muted("Change the volume in smaller steps. The bass boost for a low volume takes a moment to be lowered, so jumping " +
                                  "quickly to a much higher volume can give a strong bass for a short while."),
                            new TextBlock
                            {
                                Text = "Loudness requires the use of PEQ, so any other EQ settings will not work while loudness is on.",
                                Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0)
                            },
                            new TextBlock
                            {
                                Text = "By pressing the button and activating loudness you understand how it works and that the delay this feature causes " +
                                       "can cause excessive bass when changing volume quickly.",
                                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10)
                            },
                            _accept, _accepted),
                        Card("Loudness", ToggleRow("Loudness compensation", _chkOn), _settingsRows, _effect)
                    }
                };
                var page = window.Page("Loudness", _status, [_cboDevice], body);
                page.PropertyChanged += (_, e) =>
                {
                    if (e.Property != Visual.IsVisibleProperty || !page.IsVisible) return;
                    FillDevices();
                };
                FillDevices();
                return page;
            }

            private void ShowAccepted()
            {
                bool accepted = window._owner.LoudnessAccepted;
                _accept.IsVisible = !accepted;
                _accepted.IsVisible = accepted;
                _chkOn.IsEnabled = accepted;
                ToolTip.SetTip(_chkOn, accepted
                    ? "Add bass and treble as the volume goes down, so music sounds balanced at low volume"
                    : "Press \"I understand\" in the warning above first");
            }

            private void FillDevices()
            {
                string? selected = Ip ?? window._owner._deviceIp;
                _filling = true;
                _cboDevice.Items.Clear();
                foreach (var d in window._owner._knownDevices) _cboDevice.Items.Add(ComboItem(d.Ip, d.Name));
                int index = window._owner._knownDevices.FindIndex(d => d.Ip == selected);
                _cboDevice.SelectedIndex = index >= 0 ? index : _cboDevice.Items.Count > 0 ? 0 : -1;
                _filling = false;
                Load();
            }

            private void Load()
            {
                if (_filling) return;
                _filling = true;
                if (Ip is not { } ip)
                {
                    _status.Text = string.Empty;
                    _effect.Text = "Add a WiiM device on the Devices page first.";
                    _filling = false;
                    return;
                }
                var settings = window._owner.LoudnessFor(ip);
                _chkOn.IsChecked = settings.On;
                _reference!.Value = settings.Reference;
                _strength!.Value = settings.Strength;
                _cboBass.SelectedIndex = settings.BassBand - 1;
                _cboTreble.SelectedIndex = settings.TrebleBand - 1;
                _filling = false;
                ShowState(ip);
            }

            private LoudnessSettings Current() => new(_chkOn.IsChecked == true, _reference!.Value, _strength!.Value,
                (_cboBass.SelectedItem as ComboBoxItem)?.Tag as int? ?? LoudnessSettings.Default.BassBand,
                (_cboTreble.SelectedItem as ComboBoxItem)?.Tag as int? ?? LoudnessSettings.Default.TrebleBand);

            private void Save()
            {
                if (_filling || Ip is not { } ip) return;
                var settings = Current();
                if (settings.BassBand == settings.TrebleBand)
                {
                    var old = window._owner.LoudnessFor(ip);
                    _filling = true;
                    _cboBass.SelectedIndex = old.BassBand - 1;
                    _cboTreble.SelectedIndex = old.TrebleBand - 1;
                    _filling = false;
                    _status.Text = "Bass and treble need two different PEQ bands.";
                    return;
                }
                if (settings == window._owner.LoudnessFor(ip)) return;
                window._owner.SetLoudness(ip, settings);
                ShowState(ip);
            }

            private void ShowPreview()
            {
                var settings = Current();
                var shown = PreviewVolumes.Where(v => v < settings.Reference).ToList();
                _preview.Text = shown.Count == 0
                    ? "Loudness only adds bass and treble below the reference volume."
                    : "Adds at volume " + string.Join("  ·  ", shown.Select(v =>
                    {
                        var (bass, treble) = LoudnessGains(v, settings);
                        return string.Create(CultureInfo.InvariantCulture, $"{v}: bass +{bass:0.#} dB, treble +{treble:0.#} dB");
                    }));
            }

            private void ShowState(string ip)
            {
                var settings = window._owner.LoudnessFor(ip);
                _status.Text = settings.On ? "On" : "Off";
                string text = window._owner.LoudnessStatus(ip);
                _effect.Text = settings.On ? text.Length > 0 ? text : "Applying…" : "Loudness is off for this device.";
                ShowPreview();
            }

            public void OnLoudnessChanged(string ip)
            {
                if (ip == Ip && !_filling) ShowState(ip);
            }
        }
    }
}
