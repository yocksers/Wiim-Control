using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class LoudnessPage
        {
            private static readonly FilePickerFileType CalibrationFileType = new("Microphone calibration file") { Patterns = ["*.txt", "*.cal", "*.frd"] };
            private Window? _measureWindow;

            private void OpenMeasureWindow()
            {
                if (_measureWindow != null)
                {
                    _measureWindow.Activate();
                    return;
                }
                if (Ip is not { } ip) return;
                var measure = new LevelMeasure(window, ip, (window._owner._knownDevices.Find(d => d.Ip == ip) is { Ip.Length: > 0 } known ? known.Name : ip), UseMeasurement);
                _measureWindow = measure.Window;
                _measureWindow.Closed += (_, _) => _measureWindow = null;
                _measureWindow.Show(window);
            }

            private void UseMeasurement(int volume, double spl)
            {
                _cboSetup.SelectedIndex = 1;
                _reference!.Value = Math.Clamp(volume, LoudnessMinReference, 100);
                _referenceSpl.Value = Math.Clamp(Math.Round(spl), LoudnessMinReferenceSpl, LoudnessMaxReferenceSpl);
                ShowPreview();
                Save();
            }

            private sealed class LevelMeasure
            {
                private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(125);
                private const double BarWidth = 440;
                private const double BarHeight = 22;
                private const double BarSpan = 13;
                private const double BarLow = PinkNoise.TargetSpl - BarSpan;
                private const double BarHigh = PinkNoise.TargetSpl + BarSpan;
                private const double GreenBelow = 2;
                private const double GreenAbove = 2;
                private const double MarkerSize = 28;
                private readonly Border _marker = new()
                {
                    Width = MarkerSize, Height = MarkerSize, CornerRadius = new CornerRadius(MarkerSize / 2), Background = Brushes.White, IsVisible = false,
                    BoxShadow = BoxShadows.Parse("0 1 4 0 #99000000"),
                    Child = new PathIcon { Data = Icons.Volume, Width = 16, Height = 16, Foreground = new SolidColorBrush(Color.Parse("#202020")) }
                };
                private static readonly TimeSpan VolumeEvery = TimeSpan.FromSeconds(1);
                private readonly SettingsWindow _settings;
                private readonly string _ip;
                private readonly string _deviceName;
                private readonly Action<int, double> _use;
                private readonly ComboBox _microphones = new FitComboBox();
                private readonly TextBlock _calibration = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                private readonly TextBlock _reading = new() { Text = "—", FontSize = 44, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center };
                private readonly TextBlock _input = new() { HorizontalAlignment = HorizontalAlignment.Center, Classes = { "muted", "small" } };
                private readonly TextBlock _volume = new() { HorizontalAlignment = HorizontalAlignment.Center, Classes = { "muted" } };
                private readonly TextBlock _warning = new() { Classes = { "accent" }, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center };
                private readonly TextBlock _result = new() { Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
                private readonly Button _noise = Pill("Play pink noise");
                private readonly Button _useButton = Pill("Use as reference", accent: true);
                private readonly DispatcherTimer _timer = new() { Interval = Tick };
                private static readonly TimeSpan VolumeHold = TimeSpan.FromSeconds(2);
                private readonly LevelSlider _volumeSlider = new() { Minimum = 0, Maximum = 100, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
                private readonly TextBlock _volumeValue = new() { MinWidth = 30, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                private DateTime _volumeTouched = DateTime.MinValue;
                private bool _volumeUpdating;
                private readonly float[] _buffer = new float[SplMeter.BlockSize];
                private IMicCapture? _capture;
                private SplMeter? _meter;
                private string? _micId;
                private double? _levelOffset;
                private DateTime _volumeRead = DateTime.MinValue;
                private int? _deviceVolume;
                private double? _spl;
                private double? _inputDbfs;
                private bool _filling;
                private bool _busy;

                internal Window Window { get; }

                internal LevelMeasure(SettingsWindow settings, string ip, string deviceName, Action<int, double> use)
                {
                    _settings = settings;
                    _ip = ip;
                    _deviceName = deviceName;
                    _use = use;
                    var choose = Pill("Choose file");
                    choose.Click += async (_, _) => await ChooseCalibrationAsync();
                    var close = Pill("Close");
                    _noise.Click += async (_, _) => await ToggleNoiseAsync();
                    _useButton.Click += async (_, _) => await UseReadingAsync();
                    _volumeSlider.ValueChanged += (_, _) =>
                    {
                        _volumeValue.Text = _volumeSlider.Value.ToString(CultureInfo.InvariantCulture);
                        if (_volumeUpdating) return;
                        _volumeTouched = DateTime.UtcNow;
                        _deviceVolume = _volumeSlider.Value;
                        _settings.QueueVolume(_ip, _volumeSlider.Value);
                    };
                    var volumeRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10, Margin = new Thickness(0, 10, 0, 0) };
                    volumeRow.Children.Add(new PathIcon { Data = Icons.Volume, Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center });
                    Grid.SetColumn(_volumeSlider, 1);
                    volumeRow.Children.Add(_volumeSlider);
                    Grid.SetColumn(_volumeValue, 2);
                    volumeRow.Children.Add(_volumeValue);
                    ToolTip.SetTip(_volumeSlider, $"The volume of {deviceName}");
                    _microphones.SelectionChanged += (_, _) =>
                    {
                        if (_filling) return;
                        _settings._owner.MicDevice = (_microphones.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty;
                        OpenMicrophone();
                    };
                    var calibrationRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 4) };
                    calibrationRow.Children.Add(_calibration);
                    choose.Margin = new Thickness(12, 0, 0, 0);
                    Grid.SetColumn(choose, 1);
                    calibrationRow.Children.Add(choose);
                    var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 16, 0, 0) };
                    buttons.Children.Add(_useButton);
                    buttons.Children.Add(close);
                    var content = new StackPanel
                    {
                        Width = 480,
                        Children =
                        {
                            new TextBlock { Text = "Measure the reference level", FontSize = 16, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 6) },
                            new TextBlock { Text = "Put the microphone at your listening spot, at ear height.", Classes = { "muted" }, TextWrapping = TextWrapping.Wrap },
                            new TextBlock
                            {
                                Text = "Turn off audio enhancements and noise suppression for the microphone in the system's sound settings.",
                                Classes = { "accent" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6)
                            },
                            LabeledRow("Microphone", _microphones),
                            new TextBlock { Text = "Calibration file", Margin = new Thickness(0, 6, 0, 0) },
                            calibrationRow,
                            new Border
                            {
                                Margin = new Thickness(0, 12), Padding = new Thickness(12), CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                                Child = new StackPanel
                                {
                                    Spacing = 2,
                                    Children =
                                    {
                                        _reading,
                                        new TextBlock { Text = "dB SPL, C-weighted, slow", Classes = { "muted", "small" }, HorizontalAlignment = HorizontalAlignment.Center },
                                        LevelBar(),
                                        _volume,
                                        volumeRow,
                                        _input,
                                        _warning
                                    }
                                }
                            },
                            _noise,
                            new TextBlock
                            {
                                Text = $"Plays pink noise at {PinkNoise.LevelDbfs:0} dBFS on {_deviceName}, which stops what it's playing. Start with the volume low, then raise it on the WiiM " +
                                       $"until the meter shows {PinkNoise.TargetSpl:0} dB.",
                                Classes = { "muted", "small" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0)
                            },
                            new TextBlock
                            {
                                Text = "While the pink noise plays, EQ, RoomFit, Dynamic-EQ and other sound effects on the WiiM are turned off. " +
                                       "They come back when it stops.",
                                Classes = { "muted", "small" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0)
                            },
                            _result,
                            buttons
                        }
                    };
                    Window = new Window
                    {
                        Title = "Measure the reference level",
                        SizeToContent = SizeToContent.WidthAndHeight,
                        CanResize = false,
                        ShowInTaskbar = false,
                        WindowStartupLocation = WindowStartupLocation.CenterOwner,
                        Content = new ScaledContent { Scale = settings._scale, Child = new Border { Padding = new Thickness(20, 18), Child = content } }
                    };
                    WindowChrome.Apply(Window);
                    close.Click += (_, _) => Window.Close();
                    Window.Closed += async (_, _) => await CloseAsync();
                    _timer.Tick += async (_, _) => await TickAsync();
                    FillMicrophones();
                    ShowCalibration();
                    OpenMicrophone();
                    _timer.Start();
                    ShowReading();
                }

                private static double BarX(double spl) => Math.Clamp((spl - BarLow) / (BarHigh - BarLow), 0, 1) * BarWidth;

                private Control LevelBar()
                {
                    double greenFrom = BarX(PinkNoise.TargetSpl - GreenBelow), greenTo = BarX(PinkNoise.TargetSpl + GreenAbove);
                    var red = new SolidColorBrush(Color.Parse("#ED1C24"));
                    var green = new SolidColorBrush(Color.Parse("#22B14C"));
                    double top = (MarkerSize - BarHeight) / 2;
                    var canvas = new Canvas { Width = BarWidth, Height = MarkerSize, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
                    void Part(double from, double to, IBrush brush, CornerRadius corners)
                    {
                        var part = new Border { Width = to - from, Height = BarHeight, Background = brush, CornerRadius = corners };
                        Canvas.SetLeft(part, from);
                        Canvas.SetTop(part, top);
                        canvas.Children.Add(part);
                    }
                    Part(0, greenFrom, red, new CornerRadius(4, 0, 0, 4));
                    Part(greenFrom, greenTo, green, new CornerRadius(0));
                    Part(greenTo, BarWidth, red, new CornerRadius(0, 4, 4, 0));
                    canvas.Children.Add(_marker);
                    var label = new TextBlock
                    {
                        Text = string.Create(CultureInfo.InvariantCulture, $"{PinkNoise.TargetSpl:0} dB"), Classes = { "muted", "small" }, Width = 60, TextAlignment = TextAlignment.Center
                    };
                    var labels = new Canvas { Width = BarWidth, Height = 18, HorizontalAlignment = HorizontalAlignment.Center };
                    Canvas.SetLeft(label, (greenFrom + greenTo) / 2 - 30);
                    labels.Children.Add(label);
                    return new StackPanel { Spacing = 2, Children = { canvas, labels } };
                }

                private void ShowMarker()
                {
                    _marker.IsVisible = _spl != null;
                    if (_spl is not double spl) return;
                    Canvas.SetLeft(_marker, BarX(spl) - MarkerSize / 2);
                    Canvas.SetTop(_marker, 0);
                }

                private void FillMicrophones()
                {
                    _filling = true;
                    _microphones.Items.Clear();
                    var list = MicInputs.List();
                    foreach (var (id, name) in list) _microphones.Items.Add(new ComboBoxItem { Content = name, Tag = id });
                    string? wanted = _settings._owner.MicDevice is { Length: > 0 } saved && list.Any(m => m.Id == saved) ? saved : MicInputs.DefaultId();
                    int index = list.FindIndex(m => m.Id == wanted);
                    _microphones.SelectedIndex = index >= 0 ? index : list.Count > 0 ? 0 : -1;
                    _filling = false;
                }

                private void ShowCalibration()
                {
                    var calibration = _settings._owner.MicCalibration;
                    _calibration.Text = calibration == null
                        ? "None chosen. Use the file that came with your microphone."
                        : string.Create(CultureInfo.InvariantCulture,
                            $"{(calibration.Serial.Length > 0 ? $"Serial {calibration.Serial} · " : string.Empty)}sensitivity {calibration.Sensitivity:0.##} dB" +
                            $"{(calibration.AnalogGain is double gain ? $" · gain {gain:0.#} dB" : string.Empty)}");
                    _meter = calibration != null && _capture != null ? new SplMeter(calibration, _capture.SampleRate) : null;
                    _spl = null;
                }

                private void OpenMicrophone()
                {
                    _capture?.Dispose();
                    _capture = null;
                    _micId = (_microphones.SelectedItem as ComboBoxItem)?.Tag as string;
                    if (_micId != null) _capture = MicInputs.Open(_micId);
                    ReadInputVolume();
                    ShowCalibration();
                }

                private void ReadInputVolume() => _levelOffset = _micId != null ? MicInputs.LevelOffset(_micId, _settings._owner.MicCalibration) : null;

                private async Task ChooseCalibrationAsync()
                {
                    var files = await Window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                    {
                        Title = "Choose the microphone's calibration file", FileTypeFilter = [CalibrationFileType, FilePickerFileTypes.All]
                    });
                    if (files.Count == 0) return;
                    try
                    {
                        await using var stream = await files[0].OpenReadAsync();
                        using var reader = new StreamReader(stream);
                        if (MicCalibration.Parse(await reader.ReadToEndAsync()) is { } calibration)
                        {
                            _settings._owner.MicCalibration = calibration;
                            ReadInputVolume();
                            ShowCalibration();
                            return;
                        }
                        await Dialogs.MessageAsync(Window, "This file doesn't contain the microphone's sensitivity. Use the calibration file made for your microphone, " +
                                                           "like the ones miniDSP and Dayton Audio supply.", _settings._scale);
                    }
                    catch (Exception ex)
                    {
                        await Dialogs.MessageAsync(Window, $"Couldn't read the file: {ex.Message}", _settings._scale);
                    }
                }

                private async Task TickAsync()
                {
                    if (_busy) return;
                    _busy = true;
                    try
                    {
                        if (_capture != null && _meter != null)
                        {
                            _capture.CopyRecent(_buffer);
                            _inputDbfs = _buffer.Any(v => v != 0) ? SplMeter.InputDbfs(_buffer) : null;
                            if (_inputDbfs != null)
                            {
                                _meter.Feed(_buffer, Tick.TotalSeconds);
                                _spl = _meter.Spl(_levelOffset ?? 0);
                            }
                            else _spl = null;
                        }
                        if (DateTime.UtcNow - _volumeRead >= VolumeEvery)
                        {
                            _volumeRead = DateTime.UtcNow;
                            ReadInputVolume();
                            if (DateTime.UtcNow - _volumeTouched >= VolumeHold)
                            {
                                _deviceVolume = (await _settings._owner.GetDeviceVolumeAsync(_ip))?.Volume;
                                if (_deviceVolume is int read && DateTime.UtcNow - _volumeTouched >= VolumeHold)
                                {
                                    _volumeUpdating = true;
                                    _volumeSlider.Value = read;
                                    _volumeUpdating = false;
                                }
                            }
                        }
                        ShowReading();
                    }
                    finally { _busy = false; }
                }

                private void ShowReading()
                {
                    _reading.Text = _spl is double spl ? spl.ToString("0.0", CultureInfo.InvariantCulture) : "—";
                    ShowMarker();
                    _input.Text = _inputDbfs is double input ? string.Create(CultureInfo.InvariantCulture, $"Microphone input {input:0.0} dBFS") : string.Empty;
                    _input.IsVisible = _input.Text.Length > 0;
                    _volume.Text = _deviceName;
                    _warning.Text = _settings._owner.MicCalibration == null ? "Choose the microphone's calibration file to start measuring."
                        : _micId == null ? "No microphone was found."
                        : _capture == null ? "Couldn't open the microphone. Check that Wiim Control is allowed to use it."
                        : _spl == null ? "Waiting for sound from the microphone…"
                        : _meter?.Clipping == true ? "The microphone is overloaded. Turn the volume down."
                        : _levelOffset == null ? "Couldn't read the microphone's input volume. Set it to 100 % in the system's sound settings."
                        : string.Empty;
                    _warning.IsVisible = _warning.Text.Length > 0;
                    _useButton.IsEnabled = _spl != null && _deviceVolume != null && _meter?.Clipping != true;
                    _noise.Content = _settings._owner.IsPlayingPinkNoise(_ip) ? "Stop pink noise" : "Play pink noise";
                }

                private async Task ToggleNoiseAsync()
                {
                    _noise.IsEnabled = false;
                    if (_settings._owner.IsPlayingPinkNoise(_ip)) await _settings._owner.StopPinkNoiseAsync();
                    else if (!await _settings._owner.StartPinkNoiseAsync(_ip))
                        await Dialogs.MessageAsync(Window, $"{_deviceName} didn't start the pink noise.", _settings._scale);
                    _noise.IsEnabled = true;
                    ShowReading();
                }

                private async Task UseReadingAsync()
                {
                    if (_spl is not double spl || _deviceVolume is not int volume) return;
                    if (_settings._owner.IsPlayingPinkNoise(_ip))
                    {
                        _noise.IsEnabled = false;
                        await _settings._owner.StopPinkNoiseAsync();
                        _noise.IsEnabled = true;
                    }
                    double reference = spl;
                    _use(volume, reference);
                    _result.Text = string.Create(CultureInfo.InvariantCulture,
                        $"Reference volume set to {volume}, measured at {Math.Clamp(Math.Round(reference), LoudnessMinReferenceSpl, LoudnessMaxReferenceSpl):0} dB SPL.");
                    ShowReading();
                }

                private async Task CloseAsync()
                {
                    _timer.Stop();
                    _capture?.Dispose();
                    _capture = null;
                    if (_settings._owner.IsPlayingPinkNoise(_ip)) await _settings._owner.StopPinkNoiseAsync();
                }
            }
        }
    }
}
