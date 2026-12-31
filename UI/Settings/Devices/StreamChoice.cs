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
        private List<DropdownChoice> StreamChoices(string ip, bool streaming)
        {
            var choices = new List<DropdownChoice>
            {
                DropdownAction(streaming ? "Stop streaming from computer" : "Stream from computer", () => SetPcAudioAsync(ip, !streaming))
            };
            if (AppSounds.Supported) choices.Add(DropdownAction("Choose what to stream\u2026", () => ChooseStreamAsync(ip)));
            return choices;
        }

        private async Task ChooseStreamAsync(string ip)
        {
            var system = AppSounds.System();
            var picker = new StreamPicker(DeviceName(ip), _owner.StreamOnlyApps, _owner.StreamApps,
                () => system.Streams() is { } streams ? AppSounds.Group(streams) : null);
            bool start;
            try { start = await Dialogs.ChooseAsync(this, picker, _owner.IsPlayingPcAudio(ip) ? "Save" : "Start streaming", _scale, picker.Attach); }
            finally { picker.Stop(); }
            if (start) await ShowPcAudioResultAsync(_owner.StreamChoiceAsync(ip, picker.OnlyApps, picker.Chosen), true);
        }

        internal sealed class StreamPicker : StackPanel
        {
            private const double PickerWidth = 420;
            private const double ListHeight = 270;
            private const double Indent = 28;
            private const double IconSize = 26;
            private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);

            private sealed class Row(AudioApp app, CheckBox box, TextBlock state, Border icon)
            {
                internal AudioApp App => app;
                internal CheckBox Box => box;
                internal TextBlock State => state;
                internal Border Icon => icon;
                internal string ShownIcon = string.Empty;
            }

            private readonly Func<List<AudioApp>?> _read;
            private readonly List<Row> _rows = [];
            private readonly StackPanel _list = new();
            private readonly RadioButton _everything = new() { Content = "Everything", GroupName = "StreamChoice", MinHeight = 36 };
            private readonly RadioButton _only = new() { Content = "Only these apps", GroupName = "StreamChoice", MinHeight = 36 };
            private readonly Border _frame;
            private readonly TextBlock _empty = Muted("No app is playing sound right now. Start playback in the app you want, and it appears here.");
            private readonly DispatcherTimer _timer = new() { Interval = RefreshInterval };
            private Button? _ok;
            private bool _reading;
            private bool _stopped;

            internal bool OnlyApps => _only.IsChecked == true;
            internal List<AudioApp> Chosen => _rows.Where(r => r.Box.IsChecked == true).Select(r => r.App with { Playing = false, Icon = string.Empty }).ToList();

            internal StreamPicker(string deviceName, bool onlyApps, IReadOnlyList<AudioApp> chosen, Func<List<AudioApp>?> read)
            {
                _read = read;
                Width = PickerWidth;
                _everything.IsChecked = !onlyApps;
                _only.IsChecked = onlyApps;
                _list.Children.Add(_empty);
                _frame = new Border
                {
                    Background = Palette.Card, CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 6), Margin = new Thickness(Indent, 6, 0, 0),
                    Child = new ScrollViewer { MaxHeight = ListHeight, Content = _list }
                };
                var note = Muted("Apps that aren't chosen are only heard on this computer. A browser counts as one app, with all its tabs.");
                note.Classes.Add("small");
                note.Margin = new Thickness(Indent, 10, 0, 0);
                Children.Add(new ContentText { Text = Loc.F("Stream from computer to {0}", deviceName), Classes = { "heading" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
                Children.AddRange([_everything, _only, _frame, note]);
                foreach (var app in chosen) Add(app, true);
                _only.IsCheckedChanged += (_, _) => Sync();
                _timer.Tick += async (_, _) => await RefreshAsync();
                Sync();
            }

            internal void Attach(Button ok)
            {
                _ok = ok;
                Sync();
                _timer.Start();
                _ = RefreshAsync();
            }

            internal void Stop()
            {
                _stopped = true;
                _timer.Stop();
            }

            internal async Task RefreshAsync()
            {
                if (_reading) return;
                _reading = true;
                List<AudioApp>? apps = null;
                try { apps = await Task.Run(_read); }
                catch (Exception ex) { ErrorLog.Unexpected("App sound", ex); }
                finally { _reading = false; }
                if (apps == null || _stopped) return;
                foreach (var app in apps.OrderByDescending(a => a.Playing))
                    if (!_rows.Any(r => SameApp(r.App, app))) Add(app, false);
                foreach (var row in _rows)
                {
                    var now = apps.FirstOrDefault(a => SameApp(a, row.App));
                    row.State.Text = Loc.T(now is { Playing: true } ? "Playing now" : "Not playing");
                    if (now != null) ShowIcon(row, now.Icon);
                }
                Sync();
            }

            private static bool SameApp(AudioApp a, AudioApp b) => a.Key.Equals(b.Key, StringComparison.OrdinalIgnoreCase);

            private void Sync()
            {
                _frame.IsEnabled = OnlyApps;
                _frame.Opacity = OnlyApps ? 1 : 0.5;
                _empty.IsVisible = _rows.Count == 0;
                if (_ok != null) _ok.IsEnabled = !OnlyApps || Chosen.Count > 0;
            }

            private void Add(AudioApp app, bool chosen)
            {
                var icon = new Border
                {
                    Width = IconSize, Height = IconSize, CornerRadius = new CornerRadius(6), Background = Palette.Accent, ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center,
                    Child = new ContentText
                    {
                        Text = app.Name[..1].ToUpperInvariant(), FontWeight = FontWeight.Bold, Foreground = Brushes.White,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                    }
                };
                var name = new ContentText { Text = app.Name, TextTrimming = TextTrimming.CharacterEllipsis };
                var state = new TextBlock { Classes = { "muted", "small" } };
                var text = new StackPanel { Margin = new Thickness(12, 0), VerticalAlignment = VerticalAlignment.Center, Children = { name, state } };
                var box = new CheckBox { IsChecked = chosen, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
                Avalonia.Automation.AutomationProperties.SetName(box, app.Name);
                box.IsCheckedChanged += (_, _) => Sync();
                var line = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), MinHeight = 50, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand)
                };
                line.Children.Add(icon);
                Grid.SetColumn(text, 1);
                line.Children.Add(text);
                Grid.SetColumn(box, 2);
                line.Children.Add(box);
                icon.Tapped += (_, _) => box.IsChecked = box.IsChecked != true;
                text.Tapped += (_, _) => box.IsChecked = box.IsChecked != true;
                _rows.Add(new Row(app, box, state, icon));
                _list.Children.Add(line);
            }

            private static void ShowIcon(Row row, string icon)
            {
                if (icon == row.ShownIcon) return;
                row.ShownIcon = icon;
                _ = ShowIconAsync(row.Icon, icon);
            }

            private static async Task ShowIconAsync(Border tile, string icon)
            {
                if (await AppSounds.IconAsync(icon) is not { } picture) return;
                tile.Child = new Image { Source = picture, Stretch = Stretch.Uniform };
                tile.Background = Brushes.Transparent;
            }
        }
    }
}
