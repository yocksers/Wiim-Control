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

        internal void OnLoudnessToggled(string ip) => _loudnessView?.OnLoudnessToggled(ip);

        private sealed class LoudnessPage(SettingsWindow window)
        {
            private static readonly int[] PreviewSteps = [5, 10, 20, 35, 50];
            private readonly ComboBox _cboDevice = new() { Width = DevicePickerWidth };
            private readonly TextBlock _status = Subtitle();
            private readonly ToggleSwitch _chkOn = new();
            private readonly ToggleSwitch _chkGroup = new();
            private readonly ToggleSwitch _chkRestore = new();
            private readonly ComboBox _cboMode = new() { Width = 240 };
            private readonly ComboBox _cboCurve = new() { Width = 240 };
            private readonly ComboBox _cboTarget = new() { Width = 240 };
            private Control? _bassBandRow;
            private Control? _trebleBandRow;
            private readonly NumberBox _referenceSpl = new(LoudnessMinReferenceSpl, LoudnessMaxReferenceSpl,
                db => string.Create(CultureInfo.InvariantCulture, $"{db:0} dB SPL"), (db, step) => Math.Round(db) + step) { Width = 120 };
            private Control? _referenceSplRow;
            private readonly ToggleSwitch _chkCutMids = new();
            private readonly ToggleSwitch _chkBoost = new();
            private LevelSlider? _level;
            private Control? _referenceRow;
            private Control? _levelRow;
            private readonly ComboBox _cboBass = new() { Width = 120 };
            private readonly ComboBox _cboTreble = new() { Width = 120 };
            private readonly ComboBox _cboRoomFitBass = new() { Width = 120 };
            private readonly ComboBox _cboRoomFitTreble = new() { Width = 120 };
            private Control? _roomFitBassRow;
            private Control? _roomFitTrebleRow;
            private readonly NumberBox _bassFrequency = FrequencyBox(LoudnessMinBassFrequency, LoudnessMaxBassFrequency);
            private readonly NumberBox _trebleFrequency = FrequencyBox(LoudnessMinTrebleFrequency, LoudnessMaxTrebleFrequency);
            private readonly Button _resetFrequencies = Pill("Reset to default");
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
                _cboTarget.Items.Add(ComboItem(false, "PEQ bands"));
                _cboTarget.Items.Add(ComboItem(true, "RoomFit bands 11 and 12"));
                ToolTip.SetTip(_cboTarget, "RoomFit leaves its last two bands unused. Using them keeps your own PEQ untouched and lets you use GEQ alongside " +
                                           "Dynamic-EQ. If RoomFit is off, Dynamic-EQ turns it on with a flat curve and switches it off again when Dynamic-EQ is turned off; " +
                                           "if it's on, your current RoomFit profile is kept. The same goes for the PEQ bands: PEQ is turned on with a flat curve if it was off.");
                _cboCurve.Items.Add(ComboItem(false, "Simple"));
                _cboCurve.Items.Add(ComboItem(true, "ISO 226 equal-loudness"));
                ToolTip.SetTip(_cboCurve, "Simple adds a set amount of bass and treble per dB. ISO 226 follows the equal-loudness curves of human hearing.");
                ToolTip.SetTip(_referenceSpl, $"How loud the reference volume plays at your listening spot, {LoudnessMinReferenceSpl} to {LoudnessMaxReferenceSpl} dB SPL. " +
                                              "Measure it with a sound level meter, or leave it at 80 dB SPL. ISO 226 uses it to work out how much quieter " +
                                              "your ears hear the bass and treble.");
                ToolTip.SetTip(_cboMode, "Follow the WiiM volume, or use a fixed amount when the volume is set on an amplifier or the WiiM uses fixed volume");
                ToolTip.SetTip(_level, "How much quieter than normal you listen. Raise it when you turn the amplifier down.");
                for (int band = 1; band <= PeqBandCount; band++)
                {
                    _cboBass.Items.Add(ComboItem(band, $"Band {band}"));
                    _cboTreble.Items.Add(ComboItem(band, $"Band {band}"));
                }
                ToolTip.SetTip(_reference, "The volume where music already sounds balanced. Below it, Dynamic-EQ adds bass and treble.");
                ToolTip.SetTip(_strength, "How much bass and treble to add. 100 % follows the equal-loudness curves.");
                for (int band = 1; band <= RoomFitBandCount; band++)
                {
                    _cboRoomFitBass.Items.Add(ComboItem(band, $"Band {band}"));
                    _cboRoomFitTreble.Items.Add(ComboItem(band, $"Band {band}"));
                }
                const string roomFitBandTip = "Bands 11 and 12 are normally unused by RoomFit. Bands 1 to 10 hold your room correction, so using one of them " +
                                              "replaces that part of the correction while Dynamic-EQ is on. It comes back when Dynamic-EQ is turned off.";
                ToolTip.SetTip(_cboRoomFitBass, "The RoomFit band used for the bass shelf. " + roomFitBandTip);
                ToolTip.SetTip(_cboRoomFitTreble, "The RoomFit band used for the treble shelf. " + roomFitBandTip);
                ToolTip.SetTip(_cboBass, "The PEQ band used for the bass shelf");
                ToolTip.SetTip(_cboTreble, "The PEQ band used for the treble shelf");
                ToolTip.SetTip(_bassFrequency, $"Where the bass shelf starts, {LoudnessMinBassFrequency} to {LoudnessMaxBassFrequency} Hz. When cutting the mids, " +
                                               "everything above it is lowered; when boosting, everything below it is raised. Type a value or use the arrow keys.");
                ToolTip.SetTip(_trebleFrequency, $"Where the treble shelf starts, {LoudnessMinTrebleFrequency / 1000} to {LoudnessMaxTrebleFrequency / 1000} kHz. " +
                                                 "Everything above it is raised. Type a value, such as 12.5k, or use the arrow keys.");

                _chkOn.IsCheckedChanged += (_, _) => Save();
                _chkGroup.IsCheckedChanged += (_, _) => Save();
                _chkRestore.IsCheckedChanged += (_, _) => Save();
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
                _cboCurve.SelectionChanged += (_, _) => { ShowModeRows(); ShowPreview(); Save(); };
                _cboTarget.SelectionChanged += (_, _) => { ShowModeRows(); Save(); };
                _referenceSpl.ValueChanged += (_, _) => { ShowPreview(); Save(); };
                _chkCutMids.IsCheckedChanged += (_, _) => PickCurve(cutMids: _chkCutMids.IsChecked == true);
                _chkBoost.IsCheckedChanged += (_, _) => PickCurve(cutMids: _chkBoost.IsChecked != true);
                _cboBass.SelectionChanged += (_, _) => Save();
                _cboTreble.SelectionChanged += (_, _) => Save();
                _cboRoomFitBass.SelectionChanged += (_, _) => Save();
                _cboRoomFitTreble.SelectionChanged += (_, _) => Save();
                _bassFrequency.ValueChanged += (_, _) => { ShowFrequencyReset(); Save(); };
                _trebleFrequency.ValueChanged += (_, _) => { ShowFrequencyReset(); Save(); };
                ToolTip.SetTip(_resetFrequencies, $"Sets the shelf frequencies back to {LoudnessSettings.Default.BassFrequency} Hz and {LoudnessSettings.Default.TrebleFrequency / 1000} kHz");
                _resetFrequencies.Click += (_, _) =>
                {
                    _filling = true;
                    SelectFrequencies(LoudnessSettings.Default);
                    _filling = false;
                    ShowFrequencyReset();
                    Save();
                };
                _cboDevice.SelectionChanged += (_, _) => Load();

                _settingsRows = new StackPanel
                {
                    Children =
                    {
                        LabeledRow("Dynamic-EQ follows", _cboMode),
                        LabeledRow("Curve", _cboCurve),
                        (_referenceRow = LabeledRow("Reference volume", referenceRow)),
                        (_levelRow = LabeledRow("Listening level", levelRow)),
                        (_referenceSplRow = LabeledRow("Reference loudness", _referenceSpl)),
                        LabeledRow("Strength", strengthRow),
                        Described(ToggleRow("Cut the mids", _chkCutMids), "Lowers the midrange instead of boosting bass and treble to avoid clipping. Recommended."),
                        ToggleRow("Boost bass and treble", _chkBoost),
                        new TextBlock
                        {
                            Text = "Warning: boosting can give excessive bass for a short while when the volume is changed quickly, and loud music " +
                                   "can clip. Cutting the mids is the recommended option.",
                            Classes = { "accent" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6)
                        },
                        LabeledRow("Dynamic-EQ uses", _cboTarget),
                        (_bassBandRow = LabeledRow("Bass shelf uses PEQ", _cboBass)),
                        (_trebleBandRow = LabeledRow("Treble shelf uses PEQ", _cboTreble)),
                        (_roomFitBassRow = LabeledRow("Bass shelf uses RoomFit", _cboRoomFitBass)),
                        (_roomFitTrebleRow = LabeledRow("Treble shelf uses RoomFit", _cboRoomFitTreble)),
                        LabeledRow("Bass shelf frequency", _bassFrequency),
                        LabeledRow("Treble shelf frequency", _trebleFrequency),
                        LabeledRow("Shelf frequencies", _resetFrequencies),
                        _preview
                    }
                };
                var body = new StackPanel
                {
                    Children =
                    {
                        (_warning = Card("Warning",
                            new TextBlock { Text = "This feature is experimental!", FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) },
                            Muted("Dynamic-EQ takes a moment to follow volume changes, so quick jumps can sound bass-heavy for a short while. " +
                                  "This is strongest with Boost bass and treble."),
                            new TextBlock
                            {
                                Text = "Dynamic-EQ uses PEQ, so other EQ settings don't apply while Dynamic-EQ is on.",
                                Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0)
                            },
                            new TextBlock
                            {
                                Text = "By pressing the button and turning on Dynamic-EQ, you understand how it works and that its short delay can make " +
                                       "the sound bass-heavy when the volume changes quickly.",
                                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10)
                            },
                            _accept)),
                        Card("Dynamic-EQ", ToggleRow("Dynamic-EQ", _chkOn),
                            Described(ToggleRow("Use for the whole group", _chkGroup),
                                "When this device leads a group, the devices playing with it use these settings too. Each device follows its own volume. " +
                                "Devices with Dynamic-EQ of their own, devices that aren't in your device list and WiiM subwoofers are left out."),
                            Described(ToggleRow("Put my PEQ back when Dynamic-EQ is turned off", _chkRestore),
                                "Dynamic-EQ remembers the two PEQ bands it uses and how EQ was set for each input before it started. When Dynamic-EQ is " +
                                "turned off, or Wiim Control closes, they're put back. When this is off, the two bands are reset to 0 dB and PEQ is turned off."),
                            _settingsRows, _effect)
                    }
                };
                var page = window.Page("Dynamic-EQ", _status, [_cboDevice], body);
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
                    ? "Add bass and treble as the volume goes down, so music sounds balanced at low volume. " +
                      "Please note that GEQ will not be available while this feature is enabled, unless Dynamic-EQ uses the RoomFit bands."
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
                _chkRestore.IsChecked = settings.RestorePeq;
                _reference!.Value = settings.Reference;
                _strength!.Value = settings.Strength;
                _level!.Value = settings.Level;
                _cboMode.SelectedIndex = settings.Fixed ? 1 : 0;
                _cboCurve.SelectedIndex = settings.Iso ? 1 : 0;
                _cboTarget.SelectedIndex = settings.UseRoomFit ? 1 : 0;
                _referenceSpl.Value = settings.ReferenceSpl;
                _chkCutMids.IsChecked = settings.CutMids;
                _chkBoost.IsChecked = !settings.CutMids;
                ShowModeRows();
                _cboBass.SelectedIndex = settings.BassBand - 1;
                _cboTreble.SelectedIndex = settings.TrebleBand - 1;
                _cboRoomFitBass.SelectedIndex = settings.RoomFitBass - 1;
                _cboRoomFitTreble.SelectedIndex = settings.RoomFitTreble - 1;
                SelectFrequencies(settings);
                _filling = false;
                ShowFrequencyReset();
                ShowState(ip);
            }

            private LoudnessSettings Current()
            {
                var saved = Ip is { } ip ? window._owner.LoudnessFor(ip) : LoudnessSettings.Default;
                return new(_chkOn.IsChecked == true, _reference!.Value, _strength!.Value,
                    (_cboBass.SelectedItem as ComboBoxItem)?.Tag as int? ?? LoudnessSettings.Default.BassBand,
                    (_cboTreble.SelectedItem as ComboBoxItem)?.Tag as int? ?? LoudnessSettings.Default.TrebleBand,
                    (_cboMode.SelectedItem as ComboBoxItem)?.Tag is true, _level!.Value, _chkCutMids.IsChecked == true, _chkGroup.IsChecked == true,
                    saved.UpDelay, saved.DownDelay, _chkRestore.IsChecked == true,
                    (int)Math.Round(_bassFrequency.Value), (int)Math.Round(_trebleFrequency.Value),
                    (_cboCurve.SelectedItem as ComboBoxItem)?.Tag is true, (int)Math.Round(_referenceSpl.Value),
                    (_cboTarget.SelectedItem as ComboBoxItem)?.Tag is true,
                    (_cboRoomFitBass.SelectedItem as ComboBoxItem)?.Tag as int? ?? LoudnessSettings.Default.RoomFitBass,
                    (_cboRoomFitTreble.SelectedItem as ComboBoxItem)?.Tag as int? ?? LoudnessSettings.Default.RoomFitTreble);
            }


            private static Control Described(Control row, string description)
            {
                ToolTip.SetTip(row, description);
                return row;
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
                bool iso = (_cboCurve.SelectedItem as ComboBoxItem)?.Tag is true;
                if (_referenceSplRow != null) _referenceSplRow.IsVisible = iso;
                bool roomFit = (_cboTarget.SelectedItem as ComboBoxItem)?.Tag is true;
                if (_bassBandRow != null) _bassBandRow.IsVisible = !roomFit;
                if (_trebleBandRow != null) _trebleBandRow.IsVisible = !roomFit;
                if (_roomFitBassRow != null) _roomFitBassRow.IsVisible = roomFit;
                if (_roomFitTrebleRow != null) _roomFitTrebleRow.IsVisible = roomFit;
            }

            private static NumberBox FrequencyBox(int min, int max) =>
                new(min, max, FormatHz, (hz, step) => Math.Clamp(Math.Round(PeqGraph.RoundFrequency(hz * Math.Pow(2, step / 24.0))), min, max)) { Width = 120 };

            private static string FormatHz(double hz) => hz < 1000
                ? string.Create(CultureInfo.InvariantCulture, $"{hz:0} Hz")
                : string.Create(CultureInfo.InvariantCulture, $"{hz / 1000:0.##} kHz");

            private void SelectFrequencies(LoudnessSettings settings)
            {
                _bassFrequency.Value = settings.BassFrequency;
                _trebleFrequency.Value = settings.TrebleFrequency;
            }

            private void ShowFrequencyReset() =>
                _resetFrequencies.IsEnabled = (int)Math.Round(_bassFrequency.Value) != LoudnessSettings.Default.BassFrequency ||
                                              (int)Math.Round(_trebleFrequency.Value) != LoudnessSettings.Default.TrebleFrequency;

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
                if (settings.RoomFitBass == settings.RoomFitTreble)
                {
                    var old = window._owner.LoudnessFor(ip);
                    _filling = true;
                    _cboRoomFitBass.SelectedIndex = old.RoomFitBass - 1;
                    _cboRoomFitTreble.SelectedIndex = old.RoomFitTreble - 1;
                    _filling = false;
                    _status.Text = "Bass and treble need two different RoomFit bands.";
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
                        ? "Raise the listening level to use Dynamic-EQ."
                        : $"{verb} {LoudnessEffect(bass, treble, settings.CutMids)}, whatever the WiiM volume is.";
                    return;
                }
                var shown = PreviewSteps.Select(step => settings.Reference - step).Where(v => v >= 0).ToList();
                _preview.Text = shown.Count == 0
                    ? "Dynamic-EQ only works below the reference volume."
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
                    ? (leader != null ? $"Uses the group Dynamic-EQ of {window.DeviceName(leader)}. " : string.Empty) + (text.Length > 0 ? text : "Applying…")
                    : "Dynamic-EQ is off for this device.";
                ShowPreview();
            }

            public void OnLoudnessToggled(string ip)
            {
                if (ip != Ip || _filling) return;
                _filling = true;
                _chkOn.IsChecked = window._owner.LoudnessFor(ip).On;
                _filling = false;
                ShowState(ip);
            }

            public void OnLoudnessChanged(string ip)
            {
                if (ip == Ip && !_filling) ShowState(ip);
            }
        }
    }
}
