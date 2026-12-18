using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class OutputPage
        {
            private static readonly IBrush OutputRowActive = new SolidColorBrush(Color.Parse("#34344A"));
            private static readonly IBrush OutputRowHover = new SolidColorBrush(Color.Parse("#323232"));
            private static readonly IBrush SpeakerRowBackground = new SolidColorBrush(Color.Parse("#323232"));
            private static readonly IBrush ConnectedText = new SolidColorBrush(Color.Parse("#7EC88C"));
            private static readonly IBrush ForgetText = new SolidColorBrush(Color.Parse("#FF9C94"));
            private readonly List<BluetoothSpeaker> _btFound = [];
            private string _btSearchIp = string.Empty;
            private bool _btSearching;
            private bool _btSearched;
            private CancellationTokenSource? _btSearchCancel;
            private Border? _btCard;

            private static StreamGeometry OutputIcon(string mode) => mode switch
            {
                "AUDIO_OUTPUT_SPEAKER_MODE" => Icons.Speaker,
                "AUDIO_OUTPUT_UAC_CARD_MODE" => Icons.Usb,
                "AUDIO_OUTPUT_SPDIF_MODE" => Icons.Toslink,
                "AUDIO_OUTPUT_COAX_MODE" or "AUDIO_OUTPUT_AUX_MODE" => Icons.Rca,
                HeadphoneOutputMode => Icons.Headphones,
                _ => Icons.Output
            };

            private static (string Title, string Detail) SplitOutputName(string name)
            {
                int open = name.IndexOf(" (", StringComparison.Ordinal);
                return open > 0 && name.EndsWith(')') ? (name[..open], name[(open + 2)..^1]) : (name, string.Empty);
            }

            private Border BuildOutputListCard(string ip, OutputState state)
            {
                var rows = new StackPanel { Spacing = 2 };
                bool wiredActive = !state.BluetoothOut && !state.CastOut;
                foreach (var choice in state.Choices)
                {
                    var (title, detail) = SplitOutputName(choice.Name);
                    bool active = wiredActive && choice.Mode == state.ActiveMode;
                    rows.Children.Add(OutputRow(OutputIcon(choice.Mode), title, detail, active, chevron: false, active ? null : async () =>
                        await ChangeOutputAsync(() => window._owner.SetOutputAsync(ip, choice))));
                }
                if (wiredActive && state.ActiveMode.Length > 0 && !state.Choices.Any(c => c.Mode == state.ActiveMode))
                    rows.Children.Insert(0, OutputRow(OutputIcon(state.ActiveMode), UnlistedOutputName(state.ActiveMode), string.Empty, true, false, null));
                string bluetoothDetail = state.BluetoothOut
                    ? state.BluetoothName.Length > 0 ? state.BluetoothName : Loc.T("Connected")
                    : Loc.T("Not connected");
                rows.Children.Add(OutputRow(Icons.Bluetooth, "Bluetooth", bluetoothDetail, state.BluetoothOut, chevron: false, state.BluetoothOut ? null : () =>
                {
                    _btCard?.BringIntoView();
                    return Task.CompletedTask;
                }));
                var selectedNames = state.CastReceivers?.Where(r => r.Selected).Select(r => r.Name).ToList() ?? [];
                string castDetail = !state.CastOut ? Loc.T("Off") : selectedNames.Count > 0 ? string.Join(", ", selectedNames) : Loc.T("On");
                var cast = OutputRow(Icons.Cast, "DLNA out", castDetail, state.CastOut, chevron: true, () => ChooseCastReceiversAsync(ip));
                ToolTip.SetTip(cast, "Pick the DLNA speakers this device sends its sound to. Picking one switches DLNA out on; removing all switches it off.");
                rows.Children.Add(cast);
                return Card("Output", rows);
            }

            private Border OutputRow(StreamGeometry icon, string title, string detail, bool active, bool chevron, Func<Task>? click)
            {
                var symbol = new PathIcon
                {
                    Data = icon, Width = 18, Height = 18, Foreground = active ? Palette.Accent : Palette.TextMuted, VerticalAlignment = VerticalAlignment.Center
                };
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
                text.Children.Add(new TextBlock { Text = title, FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal });
                if (detail.Length > 0)
                    text.Children.Add(Loc.Keep(new TextBlock { Text = detail, Classes = { "muted", "small" }, TextTrimming = TextTrimming.CharacterEllipsis }));
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), MinHeight = 40 };
                grid.Children.Add(symbol);
                Grid.SetColumn(text, 1);
                grid.Children.Add(text);
                var end = active
                    ? new PathIcon { Data = Icons.Check, Width = 16, Height = 16, Foreground = Palette.Accent, VerticalAlignment = VerticalAlignment.Center }
                    : chevron ? new PathIcon { Data = Icons.ChevronRight, Width = 12, Height = 12, Foreground = Palette.TextMuted, VerticalAlignment = VerticalAlignment.Center }
                    : null;
                if (end != null)
                {
                    Grid.SetColumn(end, 2);
                    grid.Children.Add(end);
                }
                var bar = new Border
                {
                    Width = 3, CornerRadius = new CornerRadius(2), Background = Palette.Accent, HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(-10, 6, 0, 6), IsVisible = active
                };
                var row = new Border
                {
                    Child = new Panel { Children = { grid, bar } }, Padding = new Thickness(14, 4), CornerRadius = new CornerRadius(8),
                    Background = active ? OutputRowActive : Brushes.Transparent
                };
                if (click == null) return row;
                row.Cursor = new Cursor(StandardCursorType.Hand);
                row.PointerEntered += (_, _) => row.Background = OutputRowHover;
                row.PointerExited += (_, _) => row.Background = active ? OutputRowActive : Brushes.Transparent;
                row.PointerPressed += async (_, e) =>
                {
                    if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
                    e.Handled = true;
                    await click();
                };
                return row;
            }

            private static TextBlock SpeakerSection(string text) => new()
            {
                Text = Loc.T(text).ToUpper(System.Globalization.CultureInfo.CurrentCulture), FontSize = 11, FontWeight = FontWeight.SemiBold,
                Foreground = Palette.TextMuted, VerticalAlignment = VerticalAlignment.Center
            };

            private Border BuildBluetoothCard(string ip, OutputState state)
            {
                if (_btSearchIp != ip)
                {
                    _btSearchCancel?.Cancel();
                    _btFound.Clear();
                    _btSearching = _btSearched = false;
                    _btSearchIp = ip;
                }
                var paired = state.PairedSpeakers ?? [];
                var content = new StackPanel { Spacing = 8 };
                content.Children.Add(SpeakerSection("Paired devices"));
                if (paired.Count == 0) content.Children.Add(Muted("No speakers or headphones are paired with this device yet."));
                foreach (var speaker in paired)
                {
                    bool connected = state.BluetoothOut && speaker.Connected;
                    var connect = Pill(connected ? "Disconnect" : "Connect", accent: !connected);
                    connect.Click += async (_, _) => await ChangeOutputAsync(() =>
                    {
                        _lblOutputStatus.Text = connected ? "Disconnecting…" : "Connecting…";
                        return connected ? window._owner.DisconnectBluetoothSpeakerAsync(ip) : window._owner.ConnectBluetoothSpeakerAsync(ip, speaker.Address);
                    });
                    var forget = Pill("Forget");
                    forget.Foreground = ForgetText;
                    ToolTip.SetTip(forget, "Removes this device from the WiiM. It has to be paired again to be used.");
                    forget.Click += async (_, _) =>
                    {
                        if (!await Dialogs.ConfirmAsync(window, Loc.F("Forget {0}? It has to be paired again to be used.", speaker.Name), window._scale)) return;
                        await ChangeOutputAsync(() =>
                        {
                            _lblOutputStatus.Text = "Forgetting…";
                            return window._owner.ForgetBluetoothSpeakerAsync(ip, speaker);
                        });
                    };
                    content.Children.Add(SpeakerRow(speaker, connected ? "Connected" : "Not connected", connected, connect, forget));
                }

                var search = Pill(_btSearching ? "Searching…" : "Search for speakers");
                search.IsEnabled = !_btSearching;
                ToolTip.SetTip(search, "Looks for Bluetooth speakers and headphones in pairing mode for about 20 seconds");
                search.Click += (_, _) => StartBluetoothSearch(ip);
                var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 10, 0, 0) };
                header.Children.Add(SpeakerSection("Other speakers"));
                Grid.SetColumn(search, 1);
                header.Children.Add(search);
                content.Children.Add(header);
                var others = _btFound.Where(f => !paired.Any(p => p.Address.Equals(f.Address, StringComparison.OrdinalIgnoreCase))).ToList();
                foreach (var speaker in others)
                {
                    var connect = Pill("Connect", accent: true);
                    connect.Click += async (_, _) => await ChangeOutputAsync(() =>
                    {
                        _lblOutputStatus.Text = "Connecting…";
                        return window._owner.ConnectBluetoothSpeakerAsync(ip, speaker.Address);
                    });
                    content.Children.Add(SpeakerRow(speaker, "Found nearby", false, connect));
                }
                if (_btSearching) content.Children.Add(Muted("Looking for speakers… Put the speaker in pairing mode."));
                else if (_btSearched && others.Count == 0) content.Children.Add(Muted("No new speakers found. Put the speaker in pairing mode and search again."));
                content.Children.Add(new TextBlock
                {
                    Text = "Put a speaker in pairing mode, then press Search.",
                    Classes = { "muted", "small" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0)
                });
                _btCard = Card("Bluetooth", content);
                return _btCard;
            }

            private static Border SpeakerRow(BluetoothSpeaker speaker, string status, bool connected, params Button[] buttons)
            {
                var symbol = new PathIcon
                {
                    Data = Icons.Bluetooth, Width = 18, Height = 18, Foreground = connected ? Palette.Accent : Palette.TextMuted,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var text = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0),
                    Children =
                    {
                        Loc.Keep(new TextBlock { Text = speaker.Name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }),
                        new TextBlock { Text = status, Classes = { "small" }, Foreground = connected ? ConnectedText : Palette.TextMuted }
                    }
                };
                ToolTip.SetTip(text, speaker.Address);
                var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
                foreach (var button in buttons) actions.Children.Add(button);
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
                grid.Children.Add(symbol);
                Grid.SetColumn(text, 1);
                grid.Children.Add(text);
                Grid.SetColumn(actions, 2);
                grid.Children.Add(actions);
                return new Border { Child = grid, Padding = new Thickness(14, 10), CornerRadius = new CornerRadius(10), Background = SpeakerRowBackground };
            }

            private void StartBluetoothSearch(string ip)
            {
                if (_btSearching) return;
                _btSearchCancel?.Cancel();
                var cancel = new CancellationTokenSource();
                _btSearchCancel = cancel;
                _btSearching = true;
                _btSearched = false;
                _btFound.Clear();
                _ = RefreshOutputAsync(quiet: true);
                _ = Task.Run(async () =>
                {
                    List<BluetoothSpeaker> found;
                    try { found = await window._owner.ScanBluetoothSpeakersAsync(ip, cancel.Token); }
                    catch (OperationCanceledException) { return; }
                    await Dispatcher.UIThread.InvokeAsync(async () =>
                    {
                        if (cancel.IsCancellationRequested || _btSearchIp != ip) return;
                        _btSearching = false;
                        _btSearched = true;
                        _btFound.AddRange(found);
                        await RefreshOutputAsync(quiet: true);
                    });
                });
            }
        }
    }
}
