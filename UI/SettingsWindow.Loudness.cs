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
            private static readonly int[] PreviewSteps = [5, 10, 20, 35, 50];
            private readonly ComboBox _cboDevice = new() { Width = DevicePickerWidth };
            private readonly TextBlock _status = Subtitle();
            private readonly ToggleSwitch _chkOn = new();
            private readonly ToggleSwitch _chkGroup = new();
            private readonly ComboBox _cboMode = new() { Width = 240 };
            private readonly ToggleSwitch _chkCutMids = new();
            private readonly ToggleSwitch _chkBoost = new();
            private LevelSlider? _level;
            private Control? _referenceRow;
            private Control? _levelRow;
            private readonly ComboBox _cboBass = new() { Width = 120 };
            private readonly ComboBox _cboTreble = new() { Width = 120 };
            private readonly TextBlock _effect = new() { TextWrapping = TextWrapping.Wrap, Classes = { "accent" }, Margin = new Thickness(0, 8, 0, 0) };
            private readonly TextBlock _preview = new() { TextWrapping = TextWrapping.Wrap, Classes = { "muted", "small" }, Margin = new Thickness(0, 6, 0, 0) };
            private LevelSlider? _reference;
            private LevelSlider? _strength;
            private Control? _settingsRows;
            private bool _filling;
            private readonly Button _accept = Pill("I understand", accent: true);
            private Border? _warning;

            private string? Ip => AmpOf(_cboDevice);

            public Control Build()
            {
                window._loudnessView = this;
                _reference = AmpSlider(LoudnessMinReference, 100, LoudnessSettings.Default.Reference, v => $"Volume {v}", false, out var referenceRow);
                _strength = AmpSlider(LoudnessMinStrength, LoudnessMaxStrength, LoudnessSettings.Default.Strength, v => $"{v} %", false, out var strengthRow);
                _level = AmpSlider(0, LoudnessMaxLevel, LoudnessSettings.Default.Level, v => v == 0 ? "Off" : $"{v} dB quieter", false, out var levelRow);
                _cboMode.Items.Add(ComboItem(false, "The WiiM volume"));
                _cboMode.Items.Add(ComboItem(true, "A fixed level"));
                ToolTip.SetTip(_cboMode, "Follow the WiiM volume, or use a fixed amount when the volume is set on an amplifier or the WiiM uses fixed volume");
                ToolTip.SetTip(_level, "How much quieter than normal you listen. Raise it when you turn the amplifier down.");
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
                _chkGroup.IsCheckedChanged += (_, _) => Save();
                _accept.Click += (_, _) =>
                {
                    window._owner.LoudnessAccepted = true;
                    ShowAccepted();
                };
                ShowAccepted();
                _reference.ValueChanged += (_, _) => { ShowPreview(); Save(); };
                _strength.ValueChanged += (_, _) => { ShowPreview(); Save(); };
                _level.ValueChanged += (_, _) => { ShowPreview(); Save(); };
                _cboMode.SelectionChanged += (_, _) => { ShowModeRows(); ShowPreview(); Save(); };
                _chkCutMids.IsCheckedChanged += (_, _) => PickCurve(cutMids: _chkCutMids.IsChecked == true);
                _chkBoost.IsCheckedChanged += (_, _) => PickCurve(cutMids: _chkBoost.IsChecked != true);
                _cboBass.SelectionChanged += (_, _) => Save();
                _cboTreble.SelectionChanged += (_, _) => Save();
                _cboDevice.SelectionChanged += (_, _) => Load();

                _settingsRows = new StackPanel
                {
                    Children =
                    {
                        LabeledRow("Loudness follows", _cboMode),
                        (_referenceRow = LabeledRow("Reference volume", referenceRow)),
                        (_levelRow = LabeledRow("Listening level", levelRow)),
                        LabeledRow("Strength", strengthRow),
                        ToggleRow("Cut the mids", _chkCutMids),
                        RecommendedText(),
                        ToggleRow("Boost bass and treble", _chkBoost),
                        new TextBlock
                        {
                            Text = "Warning: boosting can give excessive bass for a short while when the volume is changed quickly, and loud music " +
                                   "can clip. Cutting the mids is the recommended option.",
                            Classes = { "accent" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6)
                        },
                        LabeledRow("Bass shelf uses PEQ", _cboBass),
                        LabeledRow("Treble shelf uses PEQ", _cboTreble),
                        _preview
                    }
                };
                var body = new StackPanel
                {
                    Children =
                    {
                        (_warning = Card("Warning",
                            new TextBlock { Text = "This feature is experimental!", FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) },
                            Muted("Loudness takes a moment to follow volume changes, so quick jumps can sound bass-heavy for a short while. " +
                                  "This is strongest with Boost bass and treble."),
                            new TextBlock
                            {
                                Text = "Loudness uses PEQ, so other EQ settings don't apply while loudness is on.",
                                Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0)
                            },
                            new TextBlock
                            {
                                Text = "By pressing the button and turning on loudness, you understand how it works and that its short delay can make " +
                                       "the sound bass-heavy when the volume changes quickly.",
                                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10)
                            },
                            _accept)),
                        Card("Loudness", ToggleRow("Loudness compensation", _chkOn),
                            Muted("Please note that GEQ will not be available while this feature is enabled."),
                            ToggleRow("Use for the whole group", _chkGroup),
                            Muted("When this device leads a group, the devices playing with it use these settings too. Each device follows its own " +
                                  "volume. Devices with loudness of their own, devices that aren't in your device list and WiiM subwoofers are left out."),
                            _settingsRows, _effect)
                    }
                };
                var page = window.Page("Loudness", _status, [_cboDevice], body);
                page.PropertyChanged += (_, e) =>
                {
                    if (e.Property != Visual.IsVisibleProperty || !page.IsVisible) return;
                    FillDevices();
                };
                ShowAccepted();
                FillDevices();
                return page;
            }

            private void ShowAccepted()
            {
                bool accepted = window._owner.LoudnessAccepted;
                if (_warning != null) _warning.IsVisible = !accepted;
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
                _chkGroup.IsChecked = settings.Group;
                _reference!.Value = settings.Reference;
                _strength!.Value = settings.Strength;
                _level!.Value = settings.Level;
                _cboMode.SelectedIndex = settings.Fixed ? 1 : 0;
                _chkCutMids.IsChecked = settings.CutMids;
                _chkBoost.IsChecked = !settings.CutMids;
                ShowModeRows();
                _cboBass.SelectedIndex = settings.BassBand - 1;
                _cboTreble.SelectedIndex = settings.TrebleBand - 1;
                _filling = false;
                ShowState(ip);
            }

            private LoudnessSettings Current()
            {
                var saved = Ip is { } ip ? window._owner.LoudnessFor(ip) : LoudnessSettings.Default;
                return new(_chkOn.IsChecked == true, _reference!.Value, _strength!.Value,
                    (_cboBass.SelectedItem as ComboBoxItem)?.Tag as int? ?? LoudnessSettings.Default.BassBand,
                    (_cboTreble.SelectedItem as ComboBoxItem)?.Tag as int? ?? LoudnessSettings.Default.TrebleBand,
                    (_cboMode.SelectedItem as ComboBoxItem)?.Tag is true, _level!.Value, _chkCutMids.IsChecked == true, _chkGroup.IsChecked == true,
                    saved.UpDelay, saved.DownDelay);
            }


            private static TextBlock RecommendedText()
            {
                var text = new TextBlock { Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) };
                text.Inlines ??= [];
                text.Inlines.Add(new Avalonia.Controls.Documents.Run("Lowers the midrange instead of boosting bass and treble to avoid clipping - "));
                text.Inlines.Add(new Avalonia.Controls.Documents.Run("Recommended") { Foreground = Palette.AccentText });
                return text;
            }

            private void PickCurve(bool cutMids)
            {
                if (_filling) return;
                _filling = true;
                _chkCutMids.IsChecked = cutMids;
                _chkBoost.IsChecked = !cutMids;
                _filling = false;
                ShowPreview();
                Save();
            }

            private void ShowModeRows()
            {
                bool fixedLevel = (_cboMode.SelectedItem as ComboBoxItem)?.Tag is true;
                if (_referenceRow != null) _referenceRow.IsVisible = !fixedLevel;
                if (_levelRow != null) _levelRow.IsVisible = fixedLevel;
            }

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
                string verb = settings.CutMids ? "Changes" : "Adds";
                if (settings.Fixed)
                {
                    var (bass, treble) = LoudnessGains(0, settings);
                    _preview.Text = bass == 0 && treble == 0
                        ? "Raise the listening level to add loudness."
                        : $"{verb} {LoudnessEffect(bass, treble, settings.CutMids)}, whatever the WiiM volume is.";
                    return;
                }
                var shown = PreviewSteps.Select(step => settings.Reference - step).Where(v => v >= 0).ToList();
                _preview.Text = shown.Count == 0
                    ? "Loudness only works below the reference volume."
                    : $"{verb} at volume " + string.Join("  ·  ", shown.Select(v =>
                    {
                        var (bass, treble) = Ip is { } ip ? window._owner.LoudnessPreview(ip, v, settings) : LoudnessGains(v, settings);
                        return $"{v}: {LoudnessEffect(bass, treble, settings.CutMids)}";
                    }));
            }

            private void ShowState(string ip)
            {
                var settings = window._owner.LoudnessFor(ip);
                string? leader = window._owner.LoudnessGroupLeader(ip);
                _status.Text = settings.On ? "On" : leader != null ? $"On from {window.DeviceName(leader)}" : "Off";
                string text = window._owner.LoudnessStatus(ip);
                _effect.Text = settings.On || leader != null
                    ? (leader != null ? $"Uses the group loudness of {window.DeviceName(leader)}. " : string.Empty) + (text.Length > 0 ? text : "Applying…")
                    : "Loudness is off for this device.";
                ShowPreview();
            }

            public void OnLoudnessChanged(string ip)
            {
                if (ip == Ip && !_filling) ShowState(ip);
            }
        }
    }
}
