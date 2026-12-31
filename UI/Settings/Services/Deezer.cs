using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class DeezerPage(SettingsWindow window)
        {
            private const string ThisComputer = "computer";
            private const int AllSongs = 4, AllCards = 6;
            private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(450);

            private static readonly (string Key, string Label)[] Filters =
                [("all", "All"), ("track", "Tracks"), ("artist", "Artists"), ("album", "Albums"), ("playlist", "Playlists")];

            private readonly TextBlock _status = Subtitle();
            private readonly ComboBox _cboAmp = new FitComboBox();
            private readonly Border _off = Card(null, Muted("Deezer is switched off. Switch it on in Services, under Wiim Control - Deezer."));
            private readonly Grid _browser = new() { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), Margin = new Thickness(0, 16, 0, 0) };
            private readonly TextBox _search = new()
            {
                PlaceholderText = "Search Deezer", Height = 48, CornerRadius = new CornerRadius(24), MaxWidth = 480,
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(4, 0, 16, 0)
            };
            private readonly Border _backButton = new();
            private readonly WrapPanel _chips = new() { Margin = new Thickness(0, 14, 0, 14) };
            private readonly StackPanel _results = new();
            private readonly ScrollViewer _scroll = new() { Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(-12, 0, 0, 0) };
            private readonly DispatcherTimer _typing = new() { Interval = TypingPause };
            private readonly Stack<DeezerItem?> _history = new();
            private readonly List<Bitmap> _bitmaps = [];
            private string _filter = "all";
            private string _query = string.Empty;
            private Dictionary<string, DeezerList>? _lastResults;
            private DeezerItem? _shown;
            private int _version;
            private bool _started;
            private bool _pageShown;

            public void FillDevices()
            {
                bool here = AmpOf(_cboAmp) == ThisComputer;
                window.FillAmpCombo(_cboAmp, window.HeosDevice);
                _cboAmp.Items.Add(ComboItem(ThisComputer, "This computer"));
                if (here || _cboAmp.SelectedIndex < 0) _cboAmp.SelectedIndex = _cboAmp.Items.Count - 1;
            }

            private bool OnComputer => AmpOf(_cboAmp) == ThisComputer;

            private string? PlayerDevice => AmpOf(_cboAmp) is { } ip && ip != ThisComputer ? ip : null;

            public Control Build()
            {
                ToolTip.SetTip(_cboAmp, "Where to play: a WiiM device, or Deezer on this computer");
                _cboAmp.SelectionChanged += (_, _) => { if (_pageShown) window.ShowLibraryPlayer(PlayerDevice); };
                _search.InnerLeftContent = new PathIcon
                {
                    Data = Icons.Search, Width = 20, Height = 20, Margin = new Thickness(14, 0, 4, 0), Foreground = Palette.TextMuted
                };
                _search.TextChanged += (_, _) =>
                {
                    _typing.Stop();
                    _typing.Start();
                };
                _search.KeyDown += async (_, e) =>
                {
                    if (e.Key != Key.Enter) return;
                    e.Handled = true;
                    _typing.Stop();
                    await SearchAsync();
                };
                _typing.Tick += async (_, _) =>
                {
                    _typing.Stop();
                    if ((_search.Text?.Trim() ?? string.Empty) != _query || _shown != null) await SearchAsync();
                };
                _backButton.Child = new PathIcon { Data = Icons.ChevronLeft, Width = 22, Height = 22 };
                _backButton.Width = _backButton.Height = 40;
                _backButton.CornerRadius = new CornerRadius(20);
                _backButton.Background = Palette.Card;
                _backButton.Cursor = new Cursor(StandardCursorType.Hand);
                _backButton.Margin = new Thickness(0, 0, 12, 0);
                _backButton.VerticalAlignment = VerticalAlignment.Center;
                _backButton.IsVisible = false;
                ToolTip.SetTip(_backButton, "Go back");
                _backButton.PointerEntered += (_, _) => _backButton.Background = Palette.CardActive;
                _backButton.PointerExited += (_, _) => _backButton.Background = Palette.Card;
                _backButton.Tapped += async (_, _) => await GoBackAsync();
                var searchRow = new DockPanel();
                DockPanel.SetDock(_backButton, Dock.Left);
                searchRow.Children.Add(_backButton);
                searchRow.Children.Add(_search);
                foreach (var (key, label) in Filters) _chips.Children.Add(Chip(key, label));
                UpdateChips();
                _scroll.Content = _results;
                _browser.Children.Add(searchRow);
                Grid.SetRow(_chips, 1);
                _browser.Children.Add(_chips);
                Grid.SetRow(_scroll, 2);
                _browser.Children.Add(_scroll);

                var body = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
                body.Children.Add(_off);
                Grid.SetRow(_browser, 1);
                body.Children.Add(_browser);
                ShowState();
                var (bigPlayer, _) = IconPill(Icons.Display, "Open the big player");
                bigPlayer.Click += (_, _) =>
                {
                    if (window.BigPlayerDevice() is { } ip) window.ShowNowPlayingView(ip);
                };
                window._idlePlayerDevices.Add(() => _pageShown ? PlayerDevice : null);
                var page = window.Page("Deezer", _status, [window.AppFullScreenButton(), bigPlayer, window.IdleBigPlayerButton(), _cboAmp], body, scroll: false);
                page.PropertyChanged += (_, e) =>
                {
                    if (e.Property != IsVisibleProperty) return;
                    _pageShown = page.IsVisible;
                    if (!page.IsVisible) return;
                    window.HostLibraryPlayer(_browser, 3);
                    window.ShowLibraryPlayer(PlayerDevice);
                    _ = window.RefreshDeviceStatusesAsync();
                    ShowState();
                };
                window.Closed += (_, _) => ClearResults();
                return page;
            }

            private void ShowState()
            {
                bool on = window._owner.DeezerEnabled;
                _off.IsVisible = !on;
                _browser.IsVisible = on;
                _status.Text = on ? string.Empty : "Switched off";
                if (on && !_started)
                {
                    _started = true;
                    _ = SearchAsync();
                }
            }

            private Border Chip(string key, string label)
            {
                var text = new TextBlock { Text = label, FontSize = 13 };
                var chip = new Border
                {
                    Child = text, Tag = key, CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 6), Margin = new Thickness(0, 0, 8, 8),
                    Cursor = new Cursor(StandardCursorType.Hand)
                };
                chip.PointerEntered += (_, _) => { if (_filter != key) chip.Background = Palette.InputHover; };
                chip.PointerExited += (_, _) => UpdateChips();
                chip.Tapped += async (_, _) =>
                {
                    if (_filter == key && _shown == null) return;
                    _filter = key;
                    UpdateChips();
                    await SearchAsync();
                };
                return chip;
            }

            private void UpdateChips()
            {
                foreach (var chip in _chips.Children.OfType<Border>())
                {
                    bool on = (string?)chip.Tag == _filter;
                    chip.Background = on ? White : Palette.Input;
                    if (chip.Child is TextBlock text) text.Foreground = on ? Black : Palette.Text;
                }
                _chips.IsVisible = _query.Length > 0;
            }

            private void ClearResults()
            {
                _version++;
                _results.Children.Clear();
                foreach (var bitmap in _bitmaps) bitmap.Dispose();
                _bitmaps.Clear();
                _scroll.Offset = default;
            }

            private async Task SearchAsync()
            {
                _history.Clear();
                _shown = null;
                _backButton.IsVisible = false;
                _query = _search.Text?.Trim() ?? string.Empty;
                UpdateChips();
                ClearResults();
                int version = _version;
                if (_query.Length == 0)
                {
                    await ShowHomeAsync(version);
                    return;
                }
                _status.Text = "Searching…";
                var results = await window._owner.DeezerSearchAsync(_query);
                if (version != _version) return;
                _lastResults = results;
                ShowSearch(version);
            }

            private void ShowSearch(int version)
            {
                _status.Text = string.Empty;
                if (_lastResults is not { } results)
                {
                    _results.Children.Add(Muted("Deezer didn't answer the search. Check your internet connection and try again."));
                    return;
                }
                if (results.Values.All(g => g.Items.Count == 0))
                {
                    _results.Children.Add(Heading($"No results found for “{_query}”"));
                    _results.Children.Add(Muted("Check the spelling, or try fewer or different words."));
                    return;
                }
                if (_filter == "all") ShowAll(results);
                else ShowPagedList(_filter, results[_filter], version);
            }

            private async Task ShowHomeAsync(int version)
            {
                _status.Text = "Loading…";
                var home = await window._owner.DeezerHomeAsync();
                if (version != _version) return;
                _status.Text = string.Empty;
                if (home == null)
                {
                    _results.Children.Add(Muted("Deezer didn't answer. Check your internet connection and try again."));
                    return;
                }
                if (home.Tracks.Count > 0)
                {
                    _results.Children.Add(Heading("Top tracks"));
                    var rows = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };
                    for (int i = 0; i < home.Tracks.Count; i++) rows.Children.Add(TrackRow(home.Tracks[i], i + 1, showArt: true, showAlbum: true, null, i));
                    _results.Children.Add(rows);
                }
                foreach (var (heading, items) in new[]
                         {
                             ("New releases", home.Releases), ("Popular albums", home.Albums), ("Popular playlists", home.Playlists), ("Popular artists", home.Artists)
                         })
                {
                    if (items.Count == 0) continue;
                    _results.Children.Add(Heading(heading));
                    _results.Children.Add(CardGrid(items));
                }
                _results.Children.Add(Muted("The music plays from the Deezer account that's signed in on your WiiM device in the WiiM Home app. " +
                                            "Your own Deezer favorites and playlists can't be shown here, because Deezer doesn't give other programs access to them."));
            }

            private void ShowAll(Dictionary<string, DeezerList> results)
            {
                var tracks = results["track"].Items;
                var top = results["artist"].Items.FirstOrDefault(a => a.Name.Equals(_query, StringComparison.CurrentCultureIgnoreCase))
                          ?? results["album"].Items.FirstOrDefault(a => a.Name.Equals(_query, StringComparison.CurrentCultureIgnoreCase))
                          ?? tracks.FirstOrDefault() ?? results["artist"].Items.FirstOrDefault() ?? results["album"].Items.FirstOrDefault();
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("5*,7*"), Margin = new Thickness(0, 0, 0, 28) };
                if (top != null) row.Children.Add(new StackPanel { Children = { Heading("Top result"), TopCard(top) } });
                if (tracks.Count > 0)
                {
                    var songs = new StackPanel { Margin = new Thickness(24, 0, 0, 0) };
                    songs.Children.Add(Heading("Tracks"));
                    var shown = tracks.Take(AllSongs).ToList();
                    for (int i = 0; i < shown.Count; i++) songs.Children.Add(TrackRow(shown[i], null, showArt: true, showAlbum: false, null, 0));
                    Grid.SetColumn(songs, 1);
                    row.Children.Add(songs);
                }
                _results.Children.Add(row);
                foreach (var (key, label) in new[] { ("artist", "Artists"), ("album", "Albums"), ("playlist", "Playlists") })
                {
                    var items = results[key].Items;
                    if (items.Count == 0) continue;
                    _results.Children.Add(Heading(label, () =>
                    {
                        _filter = key;
                        UpdateChips();
                        _ = SearchAsync();
                    }));
                    _results.Children.Add(CardGrid(items.Take(AllCards)));
                }
            }

            private void ShowPagedList(string kind, DeezerList first, int version)
            {
                string? next = first.Next;
                Panel holder = kind == "track" ? new StackPanel() : new WrapPanel { Margin = new Thickness(-12, 0, 0, 0) };
                var load = Pill("Load more");
                load.HorizontalAlignment = HorizontalAlignment.Center;
                load.Margin = new Thickness(0, 12, 0, 0);
                void Add(IEnumerable<DeezerItem> items)
                {
                    foreach (var item in items)
                    {
                        int number = holder.Children.Count + 1;
                        holder.Children.Add(kind == "track" ? TrackRow(item, number, showArt: true, showAlbum: true, null, 0) : ItemCard(item, version));
                    }
                    load.IsVisible = next != null;
                }
                load.Click += async (_, _) =>
                {
                    if (next == null) return;
                    load.IsEnabled = false;
                    load.Content = "Loading more…";
                    var page = await DeezerMoreAsync(next);
                    if (version != _version) return;
                    load.IsEnabled = true;
                    load.Content = "Load more";
                    if (page == null || page.Items.Count == 0)
                    {
                        load.IsVisible = false;
                        return;
                    }
                    next = page.Next;
                    Add(page.Items);
                };
                if (kind == "track") _results.Children.Add(SongHeader(showArt: true, showAlbum: true));
                _results.Children.Add(holder);
                _results.Children.Add(load);
                Add(first.Items);
            }

            private async Task OpenAsync(DeezerItem item)
            {
                if (item.Kind == "track") return;
                _history.Push(_shown);
                await ShowDetailAsync(item);
            }

            public bool StepBack()
            {
                if (_history.Count == 0 || !_backButton.IsEffectivelyVisible) return false;
                _ = GoBackAsync();
                return true;
            }

            private async Task GoBackAsync()
            {
                if (_history.Count == 0) return;
                var previous = _history.Pop();
                if (previous != null)
                {
                    await ShowDetailAsync(previous);
                    return;
                }
                _shown = null;
                _backButton.IsVisible = false;
                ClearResults();
                if (_query.Length == 0) await ShowHomeAsync(_version);
                else ShowSearch(_version);
            }

            private async Task ShowDetailAsync(DeezerItem item)
            {
                _shown = item;
                _backButton.IsVisible = true;
                ClearResults();
                int version = _version;
                _status.Text = "Loading…";
                var detail = await window._owner.DeezerDetailAsync(item);
                if (version != _version) return;
                _status.Text = string.Empty;
                if (detail == null)
                {
                    _results.Children.Add(Muted("Deezer didn't answer. Check your internet connection and try again."));
                    return;
                }
                var shown = detail.Item;
                var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 4, 0, 20) };
                header.Children.Add(Art(shown.LargeImageUrl.Length > 0 ? shown.LargeImageUrl : shown.ImageUrl, HeaderArt, shown.Kind == "artist", IconFor(shown.Kind), version));
                var words = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 0, 0) };
                words.Children.Add(new TextBlock { Text = KindName(shown.Kind), FontSize = 13 });
                words.Children.Add(new ContentText
                {
                    Text = shown.Name, FontSize = 40, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap, MaxLines = 2,
                    TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 8)
                });
                if (detail.Info.Length > 0 && detail.Info != KindName(shown.Kind))
                    words.Children.Add(new ContentText { Text = Loc.Detail(detail.Info), Classes = { "muted" }, TextWrapping = TextWrapping.Wrap });
                Grid.SetColumn(words, 1);
                header.Children.Add(words);
                _results.Children.Add(header);
                _results.Children.Add(ActionRow(shown, detail));

                if (shown.Kind == "artist")
                {
                    if (detail.Tracks.Count > 0)
                    {
                        _results.Children.Add(Heading("Popular tracks"));
                        for (int i = 0; i < detail.Tracks.Count; i++)
                            _results.Children.Add(TrackRow(detail.Tracks[i], i + 1, showArt: true, showAlbum: false, null, 0));
                    }
                    AddRelated("Albums", detail.Albums);
                    AddRelated("Fans also like", detail.Related);
                    return;
                }
                bool album = shown.Kind == "album";
                if (detail.Tracks.Count == 0)
                {
                    _results.Children.Add(Muted("There are no tracks to play here."));
                    return;
                }
                _results.Children.Add(SongHeader(showArt: !album, showAlbum: !album));
                for (int i = 0; i < detail.Tracks.Count; i++)
                    _results.Children.Add(TrackRow(detail.Tracks[i], i + 1, showArt: !album, showAlbum: !album, shown, i, inAlbum: album));
                AddRelated(album ? "More by this artist" : string.Empty, detail.Related);
            }

            private void AddRelated(string heading, List<DeezerItem> items)
            {
                if (items.Count == 0 || heading.Length == 0) return;
                _results.Children.Add(new StackPanel { Margin = new Thickness(0, 24, 0, 0), Children = { Heading(heading), CardGrid(items) } });
            }

            private static string KindName(string kind) => kind switch
            {
                "album" => "Album", "artist" => "Artist", "playlist" => "Playlist", _ => "Track"
            };

            private static StreamGeometry IconFor(string kind) => kind switch
            {
                "album" => Icons.Album, "artist" => Icons.Speaker, "playlist" => Icons.Queue, _ => Icons.Music
            };

            private Task OpenHereAsync(DeezerItem item)
            {
                OpenUrl(DeezerLink(item));
                _status.Text = $"Opened {item.Name} on Deezer in your browser or the Deezer app. Press play there to start it.";
                return Task.CompletedTask;
            }

            private async Task PlayItemAsync(DeezerItem item)
            {
                if (item.Kind is "album" or "playlist")
                {
                    await PlayAsync(item, 0, item.Name);
                    return;
                }
                if (item.Kind == "track")
                {
                    await PlayTrackAsync(item);
                    return;
                }
                await OpenAsync(item);
            }

            private async Task PlayTrackAsync(DeezerItem track)
            {
                if (OnComputer)
                {
                    await OpenHereAsync(track);
                    return;
                }
                if (track.AlbumId.Length == 0)
                {
                    await Dialogs.MessageAsync(window, $"Deezer didn't say which album {track.Name} is on, so it can't be played.", window._scale);
                    return;
                }
                _status.Text = $"Finding {track.Name}…";
                int position = await window._owner.DeezerAlbumPositionAsync(track);
                var album = new DeezerItem("album", track.AlbumId, track.Album, string.Empty, track.ImageUrl);
                await PlayAsync(album, position, track.Name);
            }

            private async Task PlayAsync(DeezerItem context, int start, string what)
            {
                if (OnComputer)
                {
                    await OpenHereAsync(context);
                    return;
                }
                if (AmpOf(_cboAmp) is not { } ip)
                {
                    await Dialogs.MessageAsync(window, "Add a WiiM device on the Devices page first.", window._scale);
                    return;
                }
                string target = window.TargetOf(ip);
                if (await window.RefuseLockedAsync(ip, target)) return;
                string name = window.DeviceName(target);
                _status.Text = $"Starting {what} on {name}…";
                string? problem = window._owner.IsDenon(target)
                    ? await window._owner.PlayDeezerOnHeosAsync(target, context.Kind, context.Id, context.Name,
                        context.ArtistName.Length > 0 ? context.ArtistName : context.Subtitle, start)
                    : await window._owner.PlayDeezerAsync(target, context.Kind, context.Id, context.Name, start);
                if (problem != null)
                {
                    _status.Text = string.Empty;
                    await Dialogs.MessageAsync(window, problem, window._scale);
                    return;
                }
                _status.Text = $"Playing {what} on {name}";
                await Task.Delay(1500);
                _ = window._owner.RefreshNowPlayingAsync();
                if (window.IsVisible) await window.RefreshDeviceStatusesAsync();
            }
        }
    }
}
