using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed class FoldersPage(SettingsWindow window)
        {
            private readonly TextBox _name = new() { Width = FieldWidth, MaxLength = 60 };
            private readonly ToggleSwitch _on = new();
            private readonly ToggleSwitch _awake = new();
            private readonly TextBlock _updated = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 16, 0) };
            private readonly Button _rescan = Pill("Rescan");
            private readonly TextBlock _hint = Muted(string.Empty);
            private readonly StackPanel _rows = new() { Spacing = 2 };
            private bool _filling;

            public Control Build()
            {
                var owner = window._owner;
                _on.IsCheckedChanged += (_, _) =>
                {
                    if (!_filling) owner.SetMusicServer(_on.IsChecked == true);
                };
                _awake.IsCheckedChanged += (_, _) =>
                {
                    if (!_filling) owner.MusicServerAwake = _awake.IsChecked == true;
                };
                _name.LostFocus += (_, _) => SaveName();
                _name.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter) SaveName();
                };
                ToolTip.SetTip(_rescan, "Look for new, changed and removed music now. Changes are also found by themselves while the server is on.");
                _rescan.Click += async (_, _) =>
                {
                    if (owner.MusicLibrary is { } library) await library.RefreshAsync();
                };
                var add = Pill("Add folder");
                add.Click += async (_, _) => await AddFolderAsync();

                _updated.Classes.Add("muted");
                var foldersHeading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8, Margin = new Thickness(0, 0, 0, 10) };
                foldersHeading.Children.Add(new StackPanel
                {
                    Spacing = 3, VerticalAlignment = VerticalAlignment.Center,
                    Children = { new TextBlock { Text = "Folders", Classes = { "heading" } }, _updated }
                });
                Grid.SetColumn(_rescan, 1);
                foldersHeading.Children.Add(_rescan);
                Grid.SetColumn(add, 2);
                foldersHeading.Children.Add(add);

                var body = new StackPanel
                {
                    Children =
                    {
                        Card("UPnP",
                            LabeledRow("Name", _name),
                            ToggleRow("DLNA server", _on),
                            ToggleRow("Prevent sleep", _awake)),
                        Card(null, foldersHeading, _rows, _hint)
                    }
                };
                var page = window.Page("Folders", null, [], body);
                owner.MusicScanChanged += Show;
                owner.MusicServerChanged += Show;
                window.Closed += (_, _) =>
                {
                    SaveName();
                    owner.MusicScanChanged -= Show;
                    owner.MusicServerChanged -= Show;
                };
                page.PropertyChanged += (_, e) =>
                {
                    if (e.Property == Visual.IsVisibleProperty && page.IsVisible) Show();
                };
                Show();
                return page;
            }

            private void SaveName()
            {
                window._owner.SetMusicServerName(_name.Text ?? string.Empty);
                _name.Text = window._owner.MusicServerName;
            }

            private async Task AddFolderAsync()
            {
                var picked = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Loc.T("Add a folder with music"), AllowMultiple = true });
                foreach (var folder in picked)
                {
                    string path = folder.TryGetLocalPath() ?? string.Empty;
                    var result = path.Length > 0 ? window._owner.AddMusicFolder(path) : MusicFolderAdded.NotFound;
                    if (result == MusicFolderAdded.AlreadyThere) await Dialogs.MessageAsync(window, Loc.F("{0} is already included.", path), window._scale);
                    else if (result == MusicFolderAdded.NotFound) await Dialogs.MessageAsync(window, "That folder can't be used. Choose a folder on this computer or on a connected drive.", window._scale);
                }
                Show();
            }

            private void Show()
            {
                var owner = window._owner;
                var library = owner.MusicLibrary;
                _filling = true;
                _on.IsChecked = owner.MusicServerOn;
                _awake.IsChecked = owner.MusicServerAwake;
                if (!_name.IsKeyboardFocusWithin) _name.Text = owner.MusicServerName;
                _filling = false;
                bool on = owner.MusicServerOn && library != null, scanning = on && library!.Scanning;
                _rescan.IsEnabled = on && !scanning && owner.MusicFolders.Count > 0;
                _updated.Text = scanning && library!.Progress is { All: > 0 } progress ? Loc.F("Reading your music… {0} of {1}", progress.Done, progress.All)
                    : scanning ? "Reading your music…"
                    : on && library!.Updated is { } updated
                        ? Loc.F("Last update: {0} · {1} songs", updated.ToString("g", CultureInfo.CurrentCulture), library.Catalog.TrackCount.ToString("N0", CultureInfo.CurrentCulture))
                        : "Last update: never";
                _hint.Text = owner.MusicServerProblem is { } problem ? Loc.F("The DLNA server couldn't start: {0}", problem)
                    : owner.MusicFolders.Count == 0 ? "Add the folders that hold your music."
                    : !owner.MusicServerOn ? "Turn on the DLNA server to play this music from Browse." : string.Empty;
                _hint.IsVisible = _hint.Text.Length > 0;
                SetRows(_rows, owner.MusicFolders.Select(f => FolderRow(f, on && library!.MissingFolders.Contains(f))));
            }

            private Control FolderRow(string path, bool missing)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
                var text = new ContentText { Text = path, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                ToolTip.SetTip(text, path);
                row.Children.Add(text);
                if (missing)
                {
                    var note = new TextBlock { Text = "Not available", Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
                    Grid.SetColumn(note, 1);
                    row.Children.Add(note);
                }
                var (remove, _) = IconButton(Icons.Delete);
                remove.Margin = new Thickness(8, 0, 0, 0);
                ToolTip.SetTip(remove, "Stop sharing this folder. The files on your computer aren't touched.");
                remove.Click += (_, _) => window._owner.RemoveMusicFolder(path);
                Grid.SetColumn(remove, 2);
                row.Children.Add(remove);
                return row;
            }
        }
    }
}
