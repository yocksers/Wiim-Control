using Avalonia.Input.Platform;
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
        private sealed partial class TidalPage(SettingsWindow window)
        {
            private const string Collection = "collection";
            private const string NewPlaylist = "newplaylist";
            private const string ThisComputer = "computer";
            private const int AllSongs = 4, AllCards = 6;
            private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(450);

            private static readonly (string Key, string Label)[] Filters =
                [("all", "All"), ("track", "Tracks"), ("artist", "Artists"), ("album", "Albums"), ("playlist", "Playlists")];

            private readonly TextBlock _status = Subtitle();
            private readonly ComboBox _cboAmp = new FitComboBox();
            private readonly TextBox _clientId = new() { PlaceholderText = "Paste your Client ID here", Width = 340 };
            private readonly Button _link = Pill("Link TIDAL account", accent: true);
            private readonly StackPanel _steps = new();
            private readonly TextBlock _relinkNote = Muted("TIDAL needs one more permission for Your mixes and New arrivals: switch on the scope recommendations.read " +
                                                           "for your app in the TIDAL developer dashboard, unlink TIDAL on the Services page, then link it again here.");
            private Border? _setup;
            private readonly Grid _browser = new() { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), IsVisible = false, Margin = new Thickness(0, 16, 0, 0) };
            private readonly TextBox _search = new()
            {
                PlaceholderText = "Search TIDAL", Height = 48, CornerRadius = new CornerRadius(24), MaxWidth = 480,
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(4, 0, 16, 0)
            };
            private readonly Border _backButton = new();
            private readonly WrapPanel _chips = new() { Margin = new Thickness(0, 14, 0, 14) };
            private readonly StackPanel _results = new();
            private readonly ScrollViewer _scroll = new() { Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(-12, 0, 0, 0) };
            private readonly DispatcherTimer _typing = new() { Interval = TypingPause };
            private readonly Stack<TidalItem?> _history = new();
            private readonly List<Bitmap> _bitmaps = [];
            private string _filter = "all";
            private string _query = string.Empty;
            private TidalSearch? _lastResults;
            private TidalItem? _shown;
            private int _version;
            private bool _started;
            private bool _pageShown;
            private CancellationTokenSource? _linking;

            public void FillDevices()
            {
                bool here = AmpOf(_cboAmp) == ThisComputer;
                window.FillAmpCombo(_cboAmp, window.HeosDevice);
                _cboAmp.Items.Add(ComboItem(ThisComputer, "This computer"));
                if (here || _cboAmp.SelectedIndex < 0) _cboAmp.SelectedIndex = _cboAmp.Items.Count - 1;
            }

            private bool OnComputer => AmpOf(_cboAmp) == ThisComputer;

            private string? PlayerDevice => AmpOf(_cboAmp) is { } ip && ip != ThisComputer ? ip : null;

            private Task OpenHereAsync(TidalItem item)
            {
                _status.Text = OpenInTidal(item)
                    ? $"Opened {item.Name} in the TIDAL app. Press play there to start it."
                    : $"Opened {item.Name} in TIDAL in your browser. Press play there to start it.";
                return Task.CompletedTask;
            }

            public Control Build()
            {
                ToolTip.SetTip(_cboAmp, "Where to play: a WiiM device, or the TIDAL app on this computer");
                _cboAmp.SelectionChanged += (_, _) => { if (_pageShown) window.ShowLibraryPlayer(PlayerDevice); };
                _clientId.Text = window._owner.TidalClientId;
                _clientId.LostFocus += (_, _) => window._owner.TidalClientId = _clientId.Text ?? string.Empty;
                _link.Click += async (_, _) => await LinkAsync();

                var dashboard = Pill("Open the TIDAL developer dashboard");
                dashboard.Click += (_, _) => OpenUrl(TidalDashboardUrl);
                var redirect = new TextBox { Text = TidalRedirectUri, IsReadOnly = true, Width = 340 };
                var copy = Pill("Copy");
                copy.Click += async (_, _) =>
                {
                    if (TopLevel.GetTopLevel(window)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(TidalRedirectUri);
                    copy.Content = "Copied";
                    DispatcherTimer.RunOnce(() => copy.Content = "Copy", TimeSpan.FromSeconds(2));
                };
                _steps.Children.Add(Muted("TIDAL asks every program that browses its music to have its own key, called a Client ID. Making one is free:"));
                _steps.Children.Add(Step("1.", "Open the TIDAL developer dashboard, sign in with your TIDAL account and create an app.", dashboard));
                _steps.Children.Add(Step("2.", "Give the app any name, add this Redirect URI, and switch on the scopes user.read, collection.read, collection.write, " +
                                               "playlists.read, playlists.write, search.read and recommendations.read. Save.",
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { redirect, copy } }));
                _steps.Children.Add(Step("3.", "Copy the app's Client ID and paste it here.", _clientId));
                _steps.Children.Add(Step("4.", "Click Link TIDAL account and allow access in the browser window that opens.", _link));
                _steps.Children.Add(Muted("The music plays from the TIDAL account that's signed in on your WiiM device. Sign in to TIDAL in the WiiM Home app " +
                                          "(Browse, then TIDAL) first if you haven't already."));
                var setup = Card(null, _steps, _relinkNote);
                _setup = setup;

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
                body.Children.Add(setup);
                Grid.SetRow(_browser, 1);
                body.Children.Add(_browser);
                ShowState();
                var (bigPlayer, _) = IconPill(Icons.Display, "Open the big player");
                bigPlayer.Click += (_, _) =>
                {
                    if (window.BigPlayerDevice() is { } ip) window.ShowNowPlayingView(ip);
                };
                window._idlePlayerDevices.Add(() => _pageShown ? PlayerDevice : null);
                var page = window.Page("TIDAL", _status, [window.AppFullScreenButton(), bigPlayer, window.IdleBigPlayerButton(), _cboAmp], body, scroll: false);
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
                window.Closed += (_, _) =>
                {
                    _linking?.Cancel();
                    ClearResults();
                };
                return page;
            }

            private static Grid Step(string number, string text, Control action)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("28,*"), Margin = new Thickness(0, 6) };
                row.Children.Add(new TextBlock { Text = number, Classes = { "muted" } });
                var stack = new StackPanel { Spacing = 8, Children = { new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap } } };
                action.HorizontalAlignment = HorizontalAlignment.Left;
                stack.Children.Add(action);
                Grid.SetColumn(stack, 1);
                row.Children.Add(stack);
                return row;
            }

            private void ShowState()
            {
                bool on = window._owner.TidalEnabled, linked = window._owner.TidalLinked;
                _steps.IsVisible = on && !linked;
                _relinkNote.IsVisible = on && window._owner.TidalNeedsRelink;
                if (_setup != null) _setup.IsVisible = _steps.IsVisible || _relinkNote.IsVisible;
                _browser.IsVisible = on && linked;
                _status.Text = !on ? "Switched off" : linked ? string.Empty : "Not linked yet";
                if (on && linked && !_started)
                {
                    _started = true;
                    _ = SearchAsync();
                }
                if (!linked) _started = false;
            }

            private async Task LinkAsync()
            {
                if (_linking != null)
                {
                    _linking.Cancel();
                    return;
                }
                window._owner.TidalClientId = _clientId.Text ?? string.Empty;
                if (window._owner.TidalClientId.Length == 0)
                {
                    await Dialogs.MessageAsync(window, "Paste the Client ID from your TIDAL app first.", window._scale);
                    return;
                }
                _linking = new CancellationTokenSource();
                _link.Content = "Waiting for TIDAL… click to cancel";
                string? problem;
                try { problem = await window._owner.LinkTidalAsync(_linking.Token); }
                catch (OperationCanceledException) { problem = null; }
                finally
                {
                    _linking.Dispose();
                    _linking = null;
                    _link.Content = "Link TIDAL account";
                }
                if (problem != null) await Dialogs.MessageAsync(window, problem, window._scale);
                ShowState();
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
                var results = await window._owner.TidalSearchAsync(_query);
                if (version != _version) return;
                _lastResults = results;
                ShowSearch(version);
            }

            private void ShowSearch(int version)
            {
                _status.Text = string.Empty;
                if (_lastResults is not { } results)
                {
                    ShowProblem(window._owner.TidalFailure("TIDAL didn't answer the search. Check your internet connection and try again."));
                    return;
                }
                if (results.Groups.Values.All(g => g.Items.Count == 0))
                {
                    _results.Children.Add(Heading($"No results found for “{_query}”"));
                    _results.Children.Add(Muted("Check the spelling, or try fewer or different words."));
                    return;
                }
                if (_filter == "all") ShowAll(results);
                else ShowFiltered(results, version);
            }

            private void ShowProblem(string message)
            {
                _status.Text = string.Empty;
                if (!window._owner.TidalLinked)
                {
                    ShowState();
                    return;
                }
                _results.Children.Add(Muted(message));
            }

            private static TidalItem CollectionItem(string kind) => kind switch
            {
                "playlist" => new TidalItem(Collection, kind, "Your playlists", string.Empty, string.Empty),
                "album" => new TidalItem(Collection, kind, "Your albums", string.Empty, string.Empty),
                _ => new TidalItem(Collection, kind, "Your artists", string.Empty, string.Empty)
            };

            private async Task ShowHomeAsync(int version)
            {
                _status.Text = "Loading My Collection…";
                var playlists = window._owner.TidalCollectionAsync("playlist", null);
                var albums = window._owner.TidalCollectionAsync("album", null);
                var artists = window._owner.TidalCollectionAsync("artist", null);
                var mixes = window._owner.TidalMixesAsync();
                await Task.WhenAll(playlists, albums, artists, mixes);
                if (version != _version) return;
                _status.Text = string.Empty;
                if (playlists.Result == null && albums.Result == null && artists.Result == null)
                {
                    ShowProblem(window._owner.TidalFailure("TIDAL didn't answer. Check your internet connection and try again."));
                    return;
                }
                var mine = new TidalItem(TidalMyTracks, TidalMyTracks, "My Tracks", "The tracks you added to My Collection", string.Empty);
                var create = new TidalItem(NewPlaylist, NewPlaylist, "New playlist", "Make an empty playlist in your TIDAL account", string.Empty);
                _results.Children.Add(Heading("My Collection"));
                _results.Children.Add(CardGrid([mine, create]));
                if (mixes.Result is { } found)
                {
                    if (found.Mixes.Count > 0)
                    {
                        _results.Children.Add(Heading("Your mixes"));
                        _results.Children.Add(CardGrid(found.Mixes));
                    }
                    if (found.NewArrivals.Count > 0)
                    {
                        _results.Children.Add(Heading("New arrivals for you"));
                        _results.Children.Add(CardGrid(found.NewArrivals));
                    }
                }
                foreach (var (kind, list) in new[] { ("playlist", playlists.Result), ("album", albums.Result), ("artist", artists.Result) })
                {
                    if (list is not { Items.Count: > 0 }) continue;
                    var collection = CollectionItem(kind);
                    _results.Children.Add(Heading(collection.Name, list.Next != null || list.Items.Count > AllCards ? () => _ = OpenAsync(collection) : null));
                    _results.Children.Add(CardGrid(list.Items.Take(AllCards)));
                }
            }

            private void ShowAll(TidalSearch results)
            {
                var tracks = results.Groups["track"].Items;
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("5*,7*"), Margin = new Thickness(0, 0, 0, 28) };
                if ((results.Top ?? tracks.FirstOrDefault()) is { } top) row.Children.Add(new StackPanel { Children = { Heading("Top result"), TopCard(top) } });
                if (tracks.Count > 0)
                {
                    var songs = new StackPanel { Margin = new Thickness(24, 0, 0, 0) };
                    songs.Children.Add(Heading("Tracks"));
                    var shown = tracks.Take(AllSongs).ToList();
                    for (int i = 0; i < shown.Count; i++)
                        songs.Children.Add(TrackRow(shown[i], null, showArt: true, showAlbum: false, shown[i].Name, [shown[i]], 0));
                    Grid.SetColumn(songs, 1);
                    row.Children.Add(songs);
                }
                _results.Children.Add(row);
                foreach (var (key, label) in new[] { ("artist", "Artists"), ("album", "Albums"), ("playlist", "Playlists") })
                {
                    var items = results.Groups[key].Items;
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

            private void ShowFiltered(TidalSearch results, int version)
            {
                var first = results.Groups[_filter];
                string kind = _filter;
                ShowPagedList(kind, first, cursor => window._owner.TidalSearchMoreAsync(results.Id, kind, cursor), version);
            }

            private void ShowPagedList(string kind, TidalList first, Func<string, Task<TidalList?>> more, int version)
            {
                var list = new List<TidalItem>(first.Items);
                string? next = first.Next;
                Panel holder = kind == "track" ? new StackPanel() : new WrapPanel { Margin = new Thickness(-12, 0, 0, 0) };
                var load = Pill("Load more");
                load.HorizontalAlignment = HorizontalAlignment.Center;
                load.Margin = new Thickness(0, 12, 0, 0);
                void Add(IEnumerable<TidalItem> items)
                {
                    foreach (var item in items)
                    {
                        int number = holder.Children.Count + 1;
                        holder.Children.Add(kind == "track"
                            ? TrackRow(item, number, showArt: true, showAlbum: true, item.Name, [item], 0)
                            : ItemCard(item, version));
                    }
                    load.IsVisible = next != null;
                }
                load.Click += async (_, _) =>
                {
                    if (next == null) return;
                    load.IsEnabled = false;
                    load.Content = "Loading more…";
                    var page = await more(next);
                    if (version != _version) return;
                    load.IsEnabled = true;
                    load.Content = "Load more";
                    if (page == null || page.Items.Count == 0)
                    {
                        load.IsVisible = false;
                        return;
                    }
                    next = page.Next;
                    list.AddRange(page.Items);
                    Add(page.Items);
                };
                if (kind == "track") _results.Children.Add(SongHeader(showArt: true, showAlbum: true));
                _results.Children.Add(holder);
                _results.Children.Add(load);
                Add(list);
            }

            private async Task OpenAsync(TidalItem item)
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

            private async Task ShowDetailAsync(TidalItem item)
            {
                _shown = item;
                _backButton.IsVisible = true;
                ClearResults();
                int version = _version;
                if (item.Kind == Collection)
                {
                    _status.Text = "Loading…";
                    var first = await window._owner.TidalCollectionAsync(item.Id, null);
                    if (version != _version) return;
                    _status.Text = string.Empty;
                    if (first == null)
                    {
                        ShowProblem(window._owner.TidalFailure("TIDAL didn't answer. Check your internet connection and try again."));
                        return;
                    }
                    _results.Children.Add(Heading(item.Name));
                    ShowPagedList(item.Id, first, cursor => window._owner.TidalCollectionAsync(item.Id, cursor), version);
                    return;
                }
                _status.Text = "Loading…";
                var detail = await window._owner.TidalDetailAsync(item);
                if (version != _version) return;
                _status.Text = string.Empty;
                if (detail == null)
                {
                    ShowProblem(window._owner.TidalFailure("TIDAL didn't answer. Check your internet connection and try again."));
                    return;
                }
                _shownDetail = detail;
                var shown = detail.Item;
                bool round = shown.Kind == "artist";
                var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 4, 0, 20) };
                header.Children.Add(Art(shown.LargeImageUrl.Length > 0 ? shown.LargeImageUrl : shown.ImageUrl, HeaderArt, round, IconFor(shown.Kind), version));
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
                            _results.Children.Add(TrackRow(detail.Tracks[i], i + 1, showArt: true, showAlbum: false, shown.Name, detail.Tracks, i));
                    }
                    if (detail.Albums.Count > 0)
                    {
                        _results.Children.Add(Heading("Albums"));
                        _results.Children.Add(CardGrid(detail.Albums));
                    }
                    AddRelated("Artist radio", detail.Radio);
                    AddRelated("Fans also like", detail.Similar);
                    return;
                }
                bool album = shown.Kind == "album";
                if (detail.Tracks.Count == 0)
                {
                    _results.Children.Add(Muted(shown.Kind == TidalMyTracks ? "You haven't added any tracks to My Collection yet."
                        : detail.Mine ? "This playlist is empty. Add tracks with Add to playlist in a track's menu." : "There are no tracks to play here."));
                    return;
                }
                _results.Children.Add(SongHeader(showArt: !album, showAlbum: !album));
                var ownPlaylist = detail.Mine && shown.Kind == "playlist" ? shown : null;
                for (int i = 0; i < detail.Tracks.Count; i++)
                    _results.Children.Add(TrackRow(detail.Tracks[i], i + 1, showArt: !album, showAlbum: !album, shown.Name, detail.Tracks, i,
                        inAlbum: album, inMyTracks: shown.Kind == TidalMyTracks, ownPlaylist: ownPlaylist));
                AddRelated("More like this", detail.Similar);
            }

            private void AddRelated(string heading, List<TidalItem>? items)
            {
                if (items is not { Count: > 0 }) return;
                var block = new StackPanel { Margin = new Thickness(0, 24, 0, 0), Children = { Heading(heading), CardGrid(items) } };
                _results.Children.Add(block);
            }

            private static string KindName(string kind) => kind switch
            {
                "album" => "Album", "artist" => "Artist", "playlist" => "Playlist", TidalMyTracks => "My Collection", _ => "Track"
            };

            private static StreamGeometry IconFor(string kind) => kind switch
            {
                "album" => Icons.Album, "artist" => Icons.Speaker, "playlist" => Icons.Queue, TidalMyTracks => Icons.Star, NewPlaylist => Icons.Plus, _ => Icons.Music
            };

            private async Task PlayItemAsync(TidalItem item)
            {
                if (OnComputer)
                {
                    await OpenHereAsync(item);
                    return;
                }
                if (item.Kind == "track")
                {
                    await PlayAsync(item.Name, item.ImageUrl, [item], 0);
                    return;
                }
                _status.Text = $"Loading {item.Name}…";
                var detail = await window._owner.TidalDetailAsync(item);
                _status.Text = string.Empty;
                if (detail == null)
                {
                    await Dialogs.MessageAsync(window, window._owner.TidalFailure("TIDAL didn't answer. Check your internet connection and try again."), window._scale);
                    return;
                }
                if (detail.Tracks.Count == 0)
                {
                    await Dialogs.MessageAsync(window, $"{item.Name} has no tracks to play.", window._scale);
                    return;
                }
                await PlayAsync(detail.Item.Name, detail.Item.ImageUrl, detail.Tracks, 0, detail.Item);
            }

            private TidalDetail? _shownDetail;

            private async Task PlayAsync(string what, string pictureUrl, IReadOnlyList<TidalItem> tracks, int start, TidalItem? container = null)
            {
                container ??= _shownDetail is { } shownDetail && ReferenceEquals(tracks, shownDetail.Tracks) ? shownDetail.Item : null;
                if (OnComputer)
                {
                    if (tracks.Count > start) await OpenHereAsync(tracks[start]);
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
                string first = tracks.Count > start ? tracks[start].Name : what;
                _status.Text = $"Starting {first} on {name}…";
                if (window._owner.IsDenon(target))
                {
                    if (await window._owner.PlayTidalOnHeosAsync(target, tracks, start, container) is { } problem)
                    {
                        _status.Text = string.Empty;
                        await Dialogs.MessageAsync(window, problem, window._scale);
                        return;
                    }
                }
                else if (!await window._owner.PlayTidalAsync(target, what, pictureUrl, tracks, start))
                {
                    _status.Text = string.Empty;
                    await Dialogs.MessageAsync(window, "The device didn't accept the tracks. Check that it's switched on and reachable.", window._scale);
                    return;
                }
                _status.Text = $"Playing {first} on {name}";
                await Task.Delay(1500);
                _ = window._owner.RefreshNowPlayingAsync();
                if (window.IsVisible) await window.RefreshDeviceStatusesAsync();
            }
        }
    }
}
