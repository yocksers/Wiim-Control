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

        private sealed partial class LoudnessPage(SettingsWindow window)
        {
            private static readonly int[] PreviewSteps = [5, 10, 20, 35, 50];
            private readonly ComboBox _cboDevice = new FitComboBox();
            private readonly TextBlock _status = Subtitle();
            private readonly ToggleSwitch _chkOn = new();
            private readonly ToggleSwitch _chkGroup = new();
            private readonly ToggleSwitch _chkRestore = new();
            private readonly ComboBox _cboMode = new FitComboBox();
            private readonly ComboBox _cboCurve = new FitComboBox();
            private readonly NumberBox _referenceSpl = new(LoudnessMinReferenceSpl, LoudnessMaxReferenceSpl,
                db => string.Create(CultureInfo.InvariantCulture, $"{db:0} dB SPL"), (db, step) => Math.Round(db) + step) { Width = 120 };
            private readonly ComboBox _cboMethod = new FitComboBox();
            private readonly TextBlock _boostWarning = new()
            {
                Text = "Warning: boosting can give excessive bass for a short while when the volume is changed quickly, and loud music " +
                       "can clip. Cutting the mids is the recommended option.",
                Classes = { "accent" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6)
            };
            private readonly TextBlock _bandsNeeded = new() { Classes = { "accent" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8) };
            private LevelSlider? _level;
            private Control? _referenceRow;
            private Control? _levelRow;
            private readonly ComboBox _cboTarget = new FitComboBox();
            private readonly ComboBox _cboBass = new FitComboBox();
            private readonly ComboBox _cboTreble = new FitComboBox();
            private readonly ToggleSwitch _chkDeep = new();
            private readonly ToggleSwitch _chkClear = new();
            private readonly ComboBox _cboMusicLevel = new FitComboBox();
            private readonly ComboBox _cboSetup = new FitComboBox();
            private readonly TextBlock _byEarHint = new()
            {
                Text = "Too much bass when you listen quietly? Lower the reference volume a little. Too thin? Raise it.",
                Classes = { "muted", "small" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4)
            };
            private Control? _measureRow;
            private Control? _musicLevelRow;
            private int _storedBassFrequency = LoudnessSettings.Default.BassFrequency;
            private readonly ComboBox _cboDeep = new FitComboBox();
            private readonly NumberBox _deepFrequency = FrequencyBox(LoudnessMinDeepFrequency, LoudnessMaxDeepFrequency);
            private Control? _deepBandRow;
            private Control? _deepFrequencyRow;
            private readonly NumberBox _speakerLow = FrequencyBox(LoudnessMinSpeakerLow, LoudnessMaxSpeakerLow);
            private readonly ToggleSwitch _chkSpeakers = new();
            private readonly WrapPanel _inputRows = new() { Margin = new Thickness(0, 8, 0, 0) };
            private int _inputRowsVersion;
            private readonly PeqGraph _graph = new() { Height = 240, Editable = false, WheelNeedsCtrl = true };
            private readonly TextBlock _graphLegend = new() { Classes = { "muted", "small" }, TextWrapping = TextWrapping.Wrap };
            private LevelSlider? _graphVolume;
            private Control? _graphVolumeRow;
            private readonly NumberBox _bassFrequency = FrequencyBox(LoudnessMinBassFrequency, LoudnessMaxBassFrequency);
            private readonly NumberBox _trebleFrequency = FrequencyBox(LoudnessMinTrebleFrequency, LoudnessMaxTrebleFrequency);
            private readonly Button _resetFrequencies = Pill("Reset to default");
            private readonly TextBlock _effect = new() { TextWrapping = TextWrapping.Wrap, Classes = { "accent" }, Margin = new Thickness(0, 8, 0, 0) };
            private readonly TextBlock _preview = new() { TextWrapping = TextWrapping.Wrap, Classes = { "muted", "small" }, Margin = new Thickness(0, 6, 0, 0) };
            private LevelSlider? _reference;
            private bool _filling;
            private readonly Button _accept = Pill("I understand", accent: true);
            private Border? _warning;

            public string? Ip => AmpOf(_cboDevice);

            public Control Build()
            {
                window._loudnessView = this;
                _reference = AmpSlider(LoudnessMinReference, 100, LoudnessSettings.Default.Reference, v => $"Volume {v}", false, out var referenceRow);
                _level = AmpSlider(0, LoudnessMaxLevel, LoudnessSettings.Default.Level, v => v == 0 ? "Off" : $"{v} dB quieter", false, out var levelRow);
                _graphVolume = AmpSlider(0, 100, 30, v => $"Volume {v}", false, out var graphVolumeRow);
                _graphVolume.ValueChanged += (_, _) => ShowGraph();
                ToolTip.SetTip(_graph, "Hold Ctrl and scroll to zoom in, add Shift to move along, and double-click to see the whole range.");
                var speakers = ToggleRow("Speakers play down to", _chkSpeakers);
                Grid.SetColumn(_chkSpeakers, 2);
                speakers.ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto");
                Grid.SetColumn(_speakerLow, 1);
                _speakerLow.Margin = new Thickness(0, 0, 12, 0);
                _speakerLow.VerticalAlignment = VerticalAlignment.Center;
                speakers.Children.Add(_speakerLow);
                _speakerLow.SizeChanged += (_, e) => speakers.MinHeight = Math.Max(speakers.MinHeight, e.NewSize.Height);
                ToolTip.SetTip(speakers, $"The lowest frequency your speakers really play, {LoudnessMinSpeakerLow} to {LoudnessMaxSpeakerLow} Hz. " +
                                            "Dynamic-EQ doesn't try to add bass below it, and the deep bass shelf never starts lower than this. " +
                                            "It isn't a filter. You can turn it off if the WiiM's own high-pass filter already removes the low bass.");
                _chkSpeakers.IsCheckedChanged += (_, _) => { ShowSpeakerLimit(); ShowPreview(); Save(); };
                _speakerLow.ValueChanged += (_, _) => { ShowPreview(); Save(); };
                _cboMode.Items.Add(ComboItem(false, "The WiiM volume"));
                _cboMode.Items.Add(ComboItem(true, "A fixed level"));
                _cboCurve.Items.Add(ComboItem(false, "Classic loudness"));
                _cboCurve.Items.Add(ComboItem(true, "ISO 226 (modern Fletcher-Munson)"));
                _cboMusicLevel.Items.Add(ComboItem(0, "0 dB · film and classical"));
                _cboMusicLevel.Items.Add(ComboItem(5, "5 dB · jazz, acoustic and older recordings"));
                _cboMusicLevel.Items.Add(ComboItem(10, "10 dB · most pop and rock"));
                _cboMusicLevel.Items.Add(ComboItem(15, "15 dB · very loud modern masters"));
                _cboMethod.Items.Add(ComboItem(true, "Cut the mids (recommended)"));
                _cboMethod.Items.Add(ComboItem(false, "Boost bass and treble"));
                ToolTip.SetTip(_cboCurve, "Classic loudness adds a set amount of bass and treble per dB, like an amplifier's loudness button.\nISO 226 follows the measured " +
                                          "equal-loudness curves of human hearing, the modern version of the Fletcher-Munson curves.");
                ToolTip.SetTip(_cboMode, "Follow the WiiM volume, or use a fixed amount when the volume is set on an amplifier or the WiiM uses fixed volume");
                ToolTip.SetTip(_level, "How much quieter than normal you listen. Raise it when you turn the amplifier down.");
                _cboTarget.Items.Add(ComboItem(false, "PEQ"));
                _cboTarget.Items.Add(ComboItem(true, "RoomFit"));
                ToolTip.SetTip(_cboTarget, "Choose what EQ Dynamic-EQ will use");
                for (int band = 1; band <= Math.Min(PeqBandCount, RoomFitUsableBands); band++)
                {
                    _cboBass.Items.Add(ComboItem(band, $"Band {band}"));
                    _cboTreble.Items.Add(ComboItem(band, $"Band {band}"));
                    _cboDeep.Items.Add(ComboItem(band, $"Band {band}"));
                }
                ToolTip.SetTip(_reference, "The volume where music already sounds balanced. Below it, Dynamic-EQ adds bass and treble.");
                _cboSetup.Items.Add(ComboItem(false, "By ear"));
                _cboSetup.Items.Add(ComboItem(true, "Measured with a microphone"));
                ToolTip.SetTip(_cboSetup, "By ear: set the reference volume to where music sounds full and balanced.\nMeasured: use a microphone to find the reference exactly.");
                ToolTip.SetTip(_cboBass, "The band used for the bass shelf, in the EQ chosen above");
                ToolTip.SetTip(_cboTreble, "The band used for the treble shelf, in the EQ chosen above");
                ToolTip.SetTip(_bassFrequency, $"Where the bass shelf starts, {LoudnessMinBassFrequency} to {LoudnessMaxBassFrequency} Hz. When cutting the mids, " +
                                               "everything above it is lowered; when boosting, everything below it is raised. Type a value or use the arrow keys.");
                ToolTip.SetTip(_trebleFrequency, $"Where the treble shelf starts, {LoudnessMinTrebleFrequency / 1000} to {LoudnessMaxTrebleFrequency / 1000} kHz. " +
                                                 "Everything above it is raised. Type a value, such as 12.5k, or use the arrow keys.");
                ToolTip.SetTip(_cboDeep, "The band used for the deep bass shelf, in the EQ chosen above");
                ToolTip.SetTip(_deepFrequency, $"Where the deep bass shelf starts, {LoudnessMinDeepFrequency} to {LoudnessMaxDeepFrequency} Hz. " +
                                               "It adds extra bass below this, on top of the bass shelf. Type a value or use the arrow keys.");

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
                _cboMusicLevel.SelectionChanged += (_, _) => { ShowPreview(); Save(); };
                _cboSetup.SelectionChanged += (_, _) => { ShowSetupRows(); ShowPreview(); Save(); };
                _level.ValueChanged += (_, _) => { ShowPreview(); Save(); };
                _cboMode.SelectionChanged += (_, _) => { ShowModeRows(); ShowPreview(); Save(); };
                _cboCurve.SelectionChanged += (_, _) => { ShowModeRows(); ShowPreview(); Save(); };
                _referenceSpl.ValueChanged += (_, _) => { ShowPreview(); Save(); };
                _cboMethod.SelectionChanged += (_, _) => { ShowMethodRows(); ShowPreview(); Save(); };
                _cboTarget.SelectionChanged += (_, _) => Save();
                _cboBass.SelectionChanged += (_, _) => Save();
                _cboTreble.SelectionChanged += (_, _) => Save();
                _chkDeep.IsCheckedChanged += (_, _) => { ShowDeepRows(); ShowPreview(); Save(); };
                _chkClear.IsCheckedChanged += (_, _) => { ShowClearRows(); ShowPreview(); Save(); };
                _cboDeep.SelectionChanged += (_, _) => Save();
                _deepFrequency.ValueChanged += (_, _) => { ShowFrequencyReset(); Save(); };
                _bassFrequency.ValueChanged += (_, _) =>
                {
                    if (!_filling && _chkClear.IsChecked != true) _storedBassFrequency = (int)Math.Round(_bassFrequency.Value);
                    ShowFrequencyReset();
                    Save();
                };
                _trebleFrequency.ValueChanged += (_, _) => { ShowFrequencyReset(); Save(); };
                ToolTip.SetTip(_resetFrequencies, $"Sets the shelf frequencies back to {LoudnessSettings.Default.BassFrequency} Hz, {LoudnessSettings.Default.DeepFrequency} Hz and {LoudnessSettings.Default.TrebleFrequency / 1000} kHz");
                _resetFrequencies.Click += (_, _) =>
                {
                    _filling = true;
                    SelectFrequencies(LoudnessSettings.Default with { KeepClear = _chkClear.IsChecked == true });
                    _filling = false;
                    ShowFrequencyReset();
                    Save();
                };
                _cboDevice.SelectionChanged += (_, _) => Load();

                ToolTip.SetTip(_cboMethod, "Cutting the mids lowers the midrange instead of boosting bass and treble, so nothing can clip. " +
                                           "Boosting raises bass and treble instead.");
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
                        Card(null,
                            ToggleRow("Dynamic-EQ", _chkOn),
                            Described(ToggleRow("Use for the whole group", _chkGroup),
                                "When this device leads a group, the devices playing with it use these settings too. Each device follows its own volume. " +
                                "Devices with Dynamic-EQ of their own, devices that aren't in your device list and WiiM subwoofers are left out."),
                            _effect,
                            new TextBlock
                            {
                                Text = "Wiim Control needs to keep running for Dynamic-EQ to work.", Classes = { "muted", "small" },
                                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0)
                            }),
                        Card("Sound",
                            LabeledRow("Dynamic-EQ follows", _cboMode),
                            LabeledRow("Setup", _cboSetup),
                            (_referenceRow = new StackPanel
                            {
                                Children =
                                {
                                    HelpRow("Reference volume", new StackPanel
                                    {
                                        Orientation = Orientation.Horizontal, Spacing = 12, Children = { (_measureRow = MeasureButton()), referenceRow }
                                    }, ShowReferenceGuide),
                                    _byEarHint
                                }
                            }),
                            (_levelRow = LabeledRow("Listening level", levelRow)),
                            LabeledRow("Curve", _cboCurve),
                            (_musicLevelRow = LabeledRow("Music level", _cboMusicLevel)),
                            LabeledRow("Method", _cboMethod),
                            _boostWarning,
                            Described(ToggleRow("Keep it clear", _chkClear),
                                "Keeps the extra bass out of the low mids, above about 200 Hz, so music and voices stay clear. " +
                                $"The bass shelf moves down to {LoudnessClearBassFrequency} Hz, and the bass and deep bass bands handle the low end."),
                            speakers,
                            Described(ToggleRow("Deep bass band", _chkDeep),
                                "Uses a third band for the deepest bass, so the bass follows the equal-loudness curve more closely below 100 Hz. " +
                                "It takes one more band from PEQ or RoomFit.")),
                        Card("Preview", (_graphVolumeRow = LabeledRow("Show at", graphVolumeRow)), _graph, _graphLegend, _preview),
                        Card("Input levels",
                            Muted("If an input plays louder or quieter than the others at the same WiiM volume, set the difference here. " +
                                  "Dynamic-EQ then adds less bass and treble for louder inputs and more for quieter ones."),
                            _inputRows),
                        SharedColumns(Card("EQ bands",
                            LabeledRow("Dynamic-EQ uses", _cboTarget),
                            _bandsNeeded,
                            ShelfHeader(),
                            ShelfRow("Bass shelf", _cboBass, _bassFrequency),
                            ShelfRow("Treble shelf", _cboTreble, _trebleFrequency),
                            (_deepBandRow = _deepFrequencyRow = ShelfRow("Deep bass", _cboDeep, _deepFrequency)),
                            new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 8), Children = { _resetFrequencies } },
                            ToggleRow("Put my PEQ back when Dynamic-EQ is turned off", _chkRestore),
                            BuildFitPanel()))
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
                      "Please note that GEQ will not be available while this feature is enabled, unless the shelves use RoomFit bands."
                    : "Press \"I understand\" in the warning above first");
            }

            private void FillDevices()
            {
                string? selected = window._openFor ?? Ip ?? window._owner._deviceIp;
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
                if (_fitPlan != null && _fitPlan.Ip != Ip) ClearFit();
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
                _level!.Value = settings.Level;
                _cboMode.SelectedIndex = settings.Fixed ? 1 : 0;
                _cboCurve.SelectedIndex = settings.Iso ? 1 : 0;
                _referenceSpl.Value = settings.ReferenceSpl;
                _cboMethod.SelectedIndex = settings.CutMids ? 0 : 1;
                ShowMethodRows();
                _chkDeep.IsChecked = settings.DeepBass;
                _chkClear.IsChecked = settings.KeepClear;
                _cboSetup.SelectedIndex = settings.Measured ? 1 : 0;
                _cboMusicLevel.SelectedIndex = Array.IndexOf(LoudnessMusicLevels, LoudnessMusicLevels.MinBy(level => Math.Abs(level - settings.MusicLevel)));
                ShowSetupRows();
                _storedBassFrequency = settings.BassFrequency;
                _speakerLow.Value = settings.SpeakerLow;
                _chkSpeakers.IsChecked = settings.LimitToSpeakers;
                ShowSpeakerLimit();
                _graphVolume!.Value = Math.Max(0, settings.Reference - 20);
                _ = LoadInputRowsAsync(ip);
                ShowModeRows();
                ShowDeepRows();
                SelectShelves(settings);
                SelectFrequencies(settings);
                ShowClearRows();
                _filling = false;
                ShowFrequencyReset();
                ShowState(ip);
            }

            private LoudnessSettings Current()
            {
                var saved = Ip is { } ip ? window._owner.LoudnessFor(ip) : LoudnessSettings.Default;
                int bass = (_cboBass.SelectedItem as ComboBoxItem)?.Tag as int? ?? LoudnessSettings.Default.BassBand;
                int treble = (_cboTreble.SelectedItem as ComboBoxItem)?.Tag as int? ?? LoudnessSettings.Default.TrebleBand;
                int deep = (_cboDeep.SelectedItem as ComboBoxItem)?.Tag as int? ?? LoudnessSettings.Default.DeepBand;
                return new(_chkOn.IsChecked == true, _reference!.Value, saved.Strength,
                    bass,
                    treble,
                    (_cboMode.SelectedItem as ComboBoxItem)?.Tag is true, _level!.Value, (_cboMethod.SelectedItem as ComboBoxItem)?.Tag is not false, _chkGroup.IsChecked == true,
                    saved.UpDelay, saved.DownDelay, _chkRestore.IsChecked == true,
                    _storedBassFrequency, (int)Math.Round(_trebleFrequency.Value),
                    (_cboCurve.SelectedItem as ComboBoxItem)?.Tag is true, (int)Math.Round(_referenceSpl.Value),
                    (_cboTarget.SelectedItem as ComboBoxItem)?.Tag is true,
                    bass,
                    treble,
                    _chkDeep.IsChecked == true,
                    deep,
                    (int)Math.Round(_deepFrequency.Value),
                    deep,
                    (int)Math.Round(_speakerLow.Value),
                    saved.InputLevels,
                    _chkClear.IsChecked == true,
                    (_cboMusicLevel.SelectedItem as ComboBoxItem)?.Tag as int? ?? LoudnessSettings.Default.MusicLevel,
                    Measured(),
                    _chkSpeakers.IsChecked == true);
            }

            private void SelectShelves(LoudnessSettings settings)
            {
                _cboTarget.SelectedIndex = settings.UseRoomFit ? 1 : 0;
                _cboBass.SelectedIndex = (settings.UseRoomFit ? settings.RoomFitBass : settings.BassBand) - 1;
                _cboTreble.SelectedIndex = (settings.UseRoomFit ? settings.RoomFitTreble : settings.TrebleBand) - 1;
                _cboDeep.SelectedIndex = (settings.UseRoomFit ? settings.RoomFitDeep : settings.DeepBand) - 1;
            }

            private void ShowSpeakerLimit() => _speakerLow.IsVisible = _chkSpeakers.IsChecked == true;

            private void ShowDeepRows()
            {
                bool deep = _chkDeep.IsChecked == true;
                if (_deepBandRow != null) _deepBandRow.IsVisible = deep;
                if (_deepFrequencyRow != null) _deepFrequencyRow.IsVisible = deep;
                _bandsNeeded.Text = deep ? "Needs three free bands in the chosen EQ." : "Needs two free bands in the chosen EQ.";
                ShowFitTexts(deep);
            }


            private static Control Described(Control row, string description)
            {
                ToolTip.SetTip(row, description);
                return row;
            }

            private bool Measured() => (_cboSetup.SelectedItem as ComboBoxItem)?.Tag is true;

            private void ShowSetupRows()
            {
                bool measured = Measured();
                if (_musicLevelRow != null) _musicLevelRow.IsVisible = measured;
                if (_measureRow != null) _measureRow.IsVisible = measured;
                _byEarHint.IsVisible = !measured;
                ShowModeRows();
            }

            private void ShowClearRows()
            {
                bool clear = _chkClear.IsChecked == true;
                bool was = _filling;
                _filling = true;
                _bassFrequency.Value = clear ? Math.Min(_storedBassFrequency, LoudnessClearBassFrequency) : _storedBassFrequency;
                _filling = was;
                _bassFrequency.IsEnabled = !clear;
                ShowFrequencyReset();
            }

            private Grid HelpRow(string text, Control field, Action help)
            {
                var (button, icon) = IconButton(Icons.Help);
                icon.Width = icon.Height = 16;
                button.Margin = new Thickness(4, 0, 0, 0);
                button.VerticalAlignment = VerticalAlignment.Center;
                ToolTip.SetTip(button, "How to find your reference volume");
                button.Click += (_, _) => help();
                var label = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
                label.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
                label.Children.Add(button);
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 4) };
                row.Children.Add(label);
                Grid.SetColumn(field, 1);
                field.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(field);
                return row;
            }

            private Control MeasureButton()
            {
                var measure = Pill("Measure with a microphone", accent: true);
                ToolTip.SetTip(measure, "Measure the reference volume with a calibrated measurement microphone, such as a miniDSP UMIK-1");
                measure.Click += (_, _) => OpenMeasureWindow();
                measure.VerticalAlignment = VerticalAlignment.Center;
                return measure;
            }

            private void ShowReferenceGuide() => _ = Measured() ? ShowMeasuredGuideAsync() : Dialogs.GuideAsync(window, "Setting the reference volume by ear",
            [
                "Play music you know well.",
                "Turn the volume to where it sounds full and balanced, your normal loud listening level.",
                "Note the volume the WiiM device is at, and enter it as the reference volume in Wiim Control.",
                "If quiet listening sounds too bassy, lower the reference volume a little. If it sounds thin, raise it."
            ], window._scale);

            private Task ShowMeasuredGuideAsync() => Dialogs.GuideAsync(window, "Finding your reference volume",
            [
                "Press Measure with a microphone and play the pink noise. Measure how loud it is at your listening spot, with the window's meter " +
                "and a calibrated microphone, a sound level app set to C-weighting, or an SPL meter.",
                $"Raise or lower the volume until it measures {PinkNoise.TargetSpl:0} dB.",
                "Note the volume the WiiM device is at, and enter it as the reference volume in Wiim Control."
            ], window._scale);

            private void ShowMethodRows() => _boostWarning.IsVisible = (_cboMethod.SelectedItem as ComboBoxItem)?.Tag is false;

            private static ColumnDefinitions ShelfColumns() =>
                [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) { SharedSizeGroup = "ShelfBand" }, new ColumnDefinition(GridLength.Auto)];

            private static Control SharedColumns(Control card)
            {
                Grid.SetIsSharedSizeScope(card, true);
                return card;
            }

            private static Control ShelfHeader()
            {
                var grid = new Grid { ColumnDefinitions = ShelfColumns(), Margin = new Thickness(0, 4, 0, 2) };
                foreach (var (text, column) in new[] { ("Band", 1), ("Starts at", 2) })
                {
                    var label = new TextBlock { Text = text, Classes = { "muted", "small" }, Margin = new Thickness(column == 1 ? 0 : 8, 0, 0, 0) };
                    if (column == 2) label.Width = 120;
                    Grid.SetColumn(label, column);
                    grid.Children.Add(label);
                }
                return grid;
            }

            private static Control ShelfRow(string text, ComboBox band, NumberBox frequency)
            {
                var grid = new Grid { ColumnDefinitions = ShelfColumns(), Margin = new Thickness(0, 3) };
                grid.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
                band.HorizontalAlignment = HorizontalAlignment.Left;
                Grid.SetColumn(band, 1);
                grid.Children.Add(band);
                frequency.Margin = new Thickness(8, 0, 0, 0);
                Grid.SetColumn(frequency, 2);
                grid.Children.Add(frequency);
                return grid;
            }

            private void ShowModeRows()
            {
                bool fixedLevel = (_cboMode.SelectedItem as ComboBoxItem)?.Tag is true;
                if (_referenceRow != null) _referenceRow.IsVisible = !fixedLevel;
                if (_levelRow != null) _levelRow.IsVisible = fixedLevel;
                bool iso = (_cboCurve.SelectedItem as ComboBoxItem)?.Tag is true;
            }

            private static NumberBox FrequencyBox(int min, int max) =>
                new(min, max, FormatHz, (hz, step) => Math.Clamp(Math.Round(PeqGraph.RoundFrequency(hz * Math.Pow(2, step / 24.0))), min, max)) { Width = 120 };

            private static string FormatHz(double hz) => hz < 1000
                ? string.Create(CultureInfo.InvariantCulture, $"{hz:0} Hz")
                : string.Create(CultureInfo.InvariantCulture, $"{hz / 1000:0.##} kHz");

            private void SelectFrequencies(LoudnessSettings settings)
            {
                _storedBassFrequency = settings.BassFrequency;
                _bassFrequency.Value = BassFrequencyOf(settings);
                _trebleFrequency.Value = settings.TrebleFrequency;
                _deepFrequency.Value = settings.DeepFrequency;
            }

            private void ShowFrequencyReset() =>
                _resetFrequencies.IsEnabled = _storedBassFrequency != LoudnessSettings.Default.BassFrequency ||
                                              (int)Math.Round(_trebleFrequency.Value) != LoudnessSettings.Default.TrebleFrequency ||
                                              (int)Math.Round(_deepFrequency.Value) != LoudnessSettings.Default.DeepFrequency;

            private void Save()
            {
                if (_filling || Ip is not { } ip) return;
                var settings = Current();
                if (settings.BassBand == settings.TrebleBand || settings.RoomFitBass == settings.RoomFitTreble)
                {
                    _filling = true;
                    SelectShelves(window._owner.LoudnessFor(ip));
                    _filling = false;
                    _status.Text = "Bass and treble need two different bands.";
                    return;
                }
                if (settings.DeepBass && (settings.DeepBand == settings.BassBand || settings.DeepBand == settings.TrebleBand))
                {
                    _filling = true;
                    SelectShelves(WithFreeDeepBand(window._owner.LoudnessFor(ip)));
                    _filling = false;
                    settings = Current();
                    _status.Text = "Bass, treble and deep bass need three different bands.";
                }
                if (settings == window._owner.LoudnessFor(ip)) return;
                window._owner.SetLoudness(ip, settings);
                ShowState(ip);
            }

            private async Task LoadInputRowsAsync(string ip)
            {
                int version = ++_inputRowsVersion;
                _inputRows.Children.Clear();
                var modes = await window._owner.GetEqSourceModesAsync(ip);
                if (version != _inputRowsVersion || Ip != ip) return;
                var sources = (modes ?? []).Select(m => m.Source).Where(s => s.Length > 0 && !s.StartsWith('\u0001')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (sources.Count == 0)
                {
                    _inputRows.Children.Add(Muted("The device didn't list its inputs."));
                    return;
                }
                var settings = window._owner.LoudnessFor(ip);
                foreach (string source in sources)
                {
                    var box = new NumberBox(-LoudnessMaxInputLevel, LoudnessMaxInputLevel,
                        db => db == 0 ? "0 dB" : string.Create(CultureInfo.InvariantCulture, $"{db:+0;-0} dB"), (db, step) => Math.Round(db) + step)
                    {
                        Width = 120, Value = InputLevelOf(settings, source)
                    };
                    ToolTip.SetTip(box, "How much louder (+) or quieter (−) this input plays than the others at the same WiiM volume");
                    box.ValueChanged += (_, _) =>
                    {
                        if (Ip != ip) return;
                        var current = window._owner.LoudnessFor(ip);
                        string levels = WithInputLevel(current.InputLevels, source, (int)Math.Round(box.Value));
                        if (levels != current.InputLevels) window._owner.SetLoudness(ip, current with { InputLevels = levels });
                    };
                    _inputRows.Children.Add(new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 24, 8),
                        Children =
                        {
                            new TextBlock { Text = window._owner.InputName(ip, source), Width = 110, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis },
                            box
                        }
                    });
                }
            }

            private void ShowGraph()
            {
                var settings = Current();
                int volume = _graphVolume?.Value ?? 0;
                if (_graphVolumeRow != null) _graphVolumeRow.IsVisible = !settings.Fixed;
                var (bass, treble, deep) = Ip is { } ip ? window._owner.LoudnessPreview(ip, volume, settings) : LoudnessGains(volume, settings);
                var set = LoudnessBands(bass, treble, deep, settings);
                var bands = Enumerable.Range(0, Math.Min(PeqBandCount, RoomFitUsableBands)).Select(_ => new PeqBand(PeqFilter.Off, 1000, 1, 0)).ToArray();
                int bassBand = (settings.UseRoomFit ? settings.RoomFitBass : settings.BassBand) - 1;
                int trebleBand = (settings.UseRoomFit ? settings.RoomFitTreble : settings.TrebleBand) - 1;
                int deepBand = (settings.UseRoomFit ? settings.RoomFitDeep : settings.DeepBand) - 1;
                bands[bassBand] = set.Low;
                bands[trebleBand] = set.High;
                if (set.Deep is { } low && deepBand != bassBand && deepBand != trebleBand) bands[deepBand] = low;
                double atMiddle = bands.Sum(b => PeqGraph.ResponseDb(b, 1000));
                IReadOnlyList<(double Frequency, double Db)>? target = null;
                if (settings.Iso)
                {
                    double below = Ip is { } device ? window._owner.LoudnessPreviewBelow(device, volume, settings) : (settings.Reference - volume) * 0.75;
                    target = [.. IsoTarget(below, settings).Select(p => (p.Frequency, p.Db + atMiddle))];
                }
                double reach = Math.Max(Math.Abs(atMiddle), Math.Max(bass + deep, treble)) + Math.Abs(atMiddle);
                _graph.Range = reach > 11 ? 24 : 12;
                _graph.Bands = bands;
                _graph.TargetCurve = target;
                _graph.LowLimit = settings.LimitToSpeakers ? settings.SpeakerLow : 0;
                _graphLegend.Text = (settings.Iso, settings.LimitToSpeakers) switch
                {
                    (true, true) => "Dashed: what your hearing needs at this volume (ISO 226). Solid: what Dynamic-EQ sets. Shaded: below what your speakers play.",
                    (true, false) => "Dashed: what your hearing needs at this volume (ISO 226). Solid: what Dynamic-EQ sets.",
                    (false, true) => "Solid: what Dynamic-EQ sets at this volume. Shaded: below what your speakers play.",
                    _ => "Solid: what Dynamic-EQ sets at this volume."
                };
            }

            private void ShowPreview()
            {
                ShowGraph();
                var settings = Current();
                string verb = Loc.T(settings.CutMids ? "Changes" : "Adds");
                if (settings.Fixed)
                {
                    var (bass, treble, deep) = LoudnessGains(0, settings);
                    _preview.Text = bass == 0 && treble == 0 && deep == 0
                        ? "Raise the listening level to use Dynamic-EQ."
                        : Loc.F("{0} {1}, whatever the WiiM volume is.", verb, Loc.T(LoudnessEffect(bass, treble, deep, settings.CutMids, settings.DeepBass)));
                    return;
                }
                var shown = PreviewSteps.Select(step => settings.Reference - step).Where(v => v >= 0).ToList();
                _preview.Text = shown.Count == 0
                    ? "Dynamic-EQ only works below the reference volume."
                    : $"{verb} {Loc.T("at volume")} " + string.Join("  ·  ", shown.Select(v =>
                    {
                        var (bass, treble, deep) = Ip is { } ip ? window._owner.LoudnessPreview(ip, v, settings) : LoudnessGains(v, settings);
                        return $"{v}: {Loc.T(LoudnessEffect(bass, treble, deep, settings.CutMids, settings.DeepBass))}";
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
