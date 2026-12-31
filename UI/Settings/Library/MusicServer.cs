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
        private sealed partial class MusicServerPage(SettingsWindow window, MusicSource source, Action renamed)
        {
            private const string ThisComputer = "computer";
            private const int ShelfCards = 12, ShelfTracks = 6, SearchTracks = 8;
            private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(450);

            private readonly TextBlock _status = Subtitle();
            private readonly ComboBox _cboAmp = new FitComboBox();
            private readonly ComboBox _cboServer = new FitComboBox { IsVisible = false };
            private readonly Button _btnAdd = Pill(string.Empty);
            private readonly Button _btnRemove = Pill(string.Empty);
            private readonly Button _btnSignIn = Pill(string.Empty, accent: true);
            private readonly Border _off = new() { Classes = { "card" } };
            private readonly Border _signIn = new() { Classes = { "card" } };
            private readonly TextBlock _signInHeading = new() { Classes = { "heading" } };
            private readonly TextBlock _signInText = Muted(string.Empty);
            private readonly Grid _browser = new() { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 16, 0, 0) };
            private readonly TextBox _search = new()
            {
                Height = 48, CornerRadius = new CornerRadius(24), MaxWidth = 480,
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(4, 0, 16, 0)
            };
            private readonly Border _backButton = new();
            private readonly StackPanel _results = new() { Margin = new Thickness(0, 16, 0, 0) };
            private readonly ScrollViewer _scroll = new() { Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(-12, 0, 0, 0) };
            private readonly DispatcherTimer _typing = new() { Interval = TypingPause };
            private readonly Stack<MusicItem?> _history = new();
            private readonly List<string> _thumbnails = [];
            private Control? _page;
            private string _query = string.Empty;
            private List<MusicShelf>? _lastResults;
            private MusicItem? _shown;
            private string? _startedFor;
            private int _version;
            private bool _pageShown;
            private bool _fillingServers;

            private MediaServer? Server => source.Server;

            public void FillDevices()
            {
                bool here = OnComputer;
                window.FillAmpCombo(_cboAmp, AnyOtherDevice);
                if (LocalPlayerSupported)
                {
                    _cboAmp.Items.Add(ComboItem(ThisComputer, "This computer"));
                    if (here || _cboAmp.SelectedIndex < 0) _cboAmp.SelectedIndex = _cboAmp.Items.Count - 1;
                }
            }

            private bool OnComputer => AmpOf(_cboAmp) == ThisComputer;

            private string? PlayerDevice => AmpOf(_cboAmp) is { } ip && ip != ThisComputer ? ip : null;

            public Control Build()
            {
                ToolTip.SetTip(_cboAmp, "Where to play: a WiiM device or this computer");
                _cboAmp.SelectionChanged += (_, _) => { if (_pageShown) window.ShowLibraryPlayer(PlayerDevice, OnComputer); };
                ToolTip.SetTip(_cboServer, "The server to play from");
                _cboServer.SelectionChanged += (_, _) =>
                {
                    if (_fillingServers || (_cboServer.SelectedItem as ComboBoxItem)?.Tag is not MediaServer server) return;
                    source.Select(server);
                    ShowState();
                };
                _btnAdd.Content = source.AddText;
                ToolTip.SetTip(_btnAdd, source.AddTip);
                _btnAdd.Click += async (_, _) => await AddAsync(_btnAdd);
                _btnSignIn.Content = source.AddText;
                ToolTip.SetTip(_btnSignIn, source.AddTip);
                _btnSignIn.Click += async (_, _) => await AddAsync(_btnSignIn);
                _btnSignIn.HorizontalAlignment = HorizontalAlignment.Left;
                _btnRemove.Content = source.RemoveText;
                ToolTip.SetTip(_btnRemove, source.RemoveTip);
                _btnRemove.Click += async (_, _) => await RemoveAsync();
                _signIn.Child = new StackPanel { Spacing = 12, Children = { _signInHeading, _signInText, _btnSignIn } };
                _off.Child = Muted(source.OffText);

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
                _scroll.Content = _results;
                _browser.Children.Add(searchRow);
                Grid.SetRow(_scroll, 1);
                _browser.Children.Add(_scroll);

                var body = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
                body.Children.Add(_off);
                Grid.SetRow(_signIn, 1);
                body.Children.Add(_signIn);
                Grid.SetRow(_browser, 2);
                body.Children.Add(_browser);
                var (bigPlayer, _) = IconPill(Icons.Display, "Open the big player");
                bigPlayer.Click += (_, _) =>
                {
                    if (window.BigPlayerDevice() is { } ip) window.ShowNowPlayingView(ip);
                };
                window._idlePlayerDevices.Add(() => _pageShown ? PlayerDevice : null);
                var page = window.Page(source.Title, _status,
                    [window.AppFullScreenButton(), bigPlayer, window.IdleBigPlayerButton(), _btnAdd, _btnRemove, _cboServer, _cboAmp], body, scroll: false);
                _page = page;
                page.PropertyChanged += (_, e) =>
                {
                    if (e.Property != IsVisibleProperty) return;
                    _pageShown = page.IsVisible;
                    if (!page.IsVisible) return;
                    window.HostLibraryPlayer(_browser, 2);
                    window.ShowLibraryPlayer(PlayerDevice, OnComputer);
                    _ = window.RefreshDeviceStatusesAsync();
                    ShowState();
                };
                window.Closed += (_, _) => ClearResults();
                ShowState();
                return page;
            }

            private void FillServers()
            {
                var servers = source.Servers;
                _fillingServers = true;
                try
                {
                    _cboServer.Items.Clear();
                    foreach (var server in servers) _cboServer.Items.Add(ComboItem(server, server.Name));
                    _cboServer.SelectedIndex = Server is { } current ? servers.ToList().FindIndex(s => s.Udn == current.Udn) : -1;
                }
                finally { _fillingServers = false; }
                _cboServer.IsVisible = servers.Count > 1;
            }

            private void ShowState()
            {
                bool on = source.Enabled;
                var server = Server;
                if (_page != null && window._pageTitles.TryGetValue(_page, out var title)) title.Text = source.Title;
                renamed();
                _signInHeading.Text = source.SignInHeading;
                _signInText.Text = source.SignInText;
                _search.PlaceholderText = source.SearchHint;
                _off.IsVisible = !on;
                _signIn.IsVisible = on && server == null;
                _browser.IsVisible = on && server != null;
                _btnRemove.IsVisible = on && server != null;
                _btnAdd.IsVisible = on && server != null && source.AddWhenSignedIn;
                FillServers();
                if (!on) _status.Text = "Switched off";
                if (!on || server == null)
                {
                    _startedFor = null;
                    return;
                }
                if (_startedFor == server.Udn) return;
                _startedFor = server.Udn;
                _status.Text = string.Empty;
                _search.Text = string.Empty;
                _ = SearchAsync();
            }

            private async Task AddAsync(Button button)
            {
                if (await source.AddAsync(button, _status)) _startedFor = null;
                ShowState();
            }

            private async Task RemoveAsync()
            {
                if (Server is not { } server || !await source.RemoveAsync(server)) return;
                _startedFor = null;
                ClearResults();
                ShowState();
            }

            private void ClearResults()
            {
                _version++;
                _results.Children.Clear();
                foreach (var key in _thumbnails) window._owner.LibraryThumbnails.Release(key);
                _thumbnails.Clear();
                _scroll.Offset = default;
            }

            private string NoAnswer => $"Your {source.ServerName} didn't answer. Check that it's running and that this computer can reach it.";

            private async Task SearchAsync()
            {
                if (Server is not { } server) return;
                _history.Clear();
                _shown = null;
                _backButton.IsVisible = false;
                _query = _search.Text?.Trim() ?? string.Empty;
                ClearResults();
                int version = _version;
                if (_query.Length == 0)
                {
                    await ShowHomeAsync(server, version, retry: true);
                    return;
                }
                _status.Text = "Searching…";
                var results = await source.SearchAsync(server, _query);
                if (version != _version) return;
                _lastResults = results;
                ShowSearch();
            }

            private void ShowSearch()
            {
                _status.Text = string.Empty;
                if (_lastResults is not { } shelves)
                {
                    _results.Children.Add(Muted(NoAnswer));
                    return;
                }
                if (shelves.Count == 0)
                {
                    _results.Children.Add(Heading($"No results found for “{_query}”"));
                    _results.Children.Add(Muted("Check the spelling, or try fewer or different words."));
                    return;
                }
                foreach (var shelf in shelves) AddShelf(shelf, SearchTracks);
            }

            private async Task ShowHomeAsync(MediaServer server, int version, bool retry = false)
            {
                _status.Text = "Loading…";
                var shelves = await source.HomeAsync(server);
                if (version != _version) return;
                _status.Text = string.Empty;
                if (shelves == null)
                {
                    if (retry && await source.ReconnectAsync(server) && version == _version)
                    {
                        await ShowHomeAsync(server, version);
                        return;
                    }
                    _results.Children.Add(Muted(NoAnswer));
                    return;
                }
                if (shelves.Count == 0)
                {
                    _results.Children.Add(Muted("There's no music on this server yet."));
                    return;
                }
                foreach (var shelf in shelves) AddShelf(shelf, ShelfTracks);
            }

            private void AddShelf(MusicShelf shelf, int tracks)
            {
                if (shelf.Title.Length > 0)
                    _results.Children.Add(Heading(shelf.Title, shelf.All is { } all ? () => _ = OpenAsync(all) : null));
                if (shelf.Tiles)
                {
                    _results.Children.Add(RecentTiles(shelf.Items));
                    return;
                }
                if (shelf.Kind != "track")
                {
                    _results.Children.Add(CardGrid(shelf.Items.Take(ShelfCards)));
                    return;
                }
                var rows = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };
                foreach (var track in shelf.Items.Take(tracks)) rows.Children.Add(TrackRow(track, null, showArt: true, showAlbum: true, null, 0));
                _results.Children.Add(rows);
            }

            private async Task OpenAsync(MusicItem item)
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
                if (_query.Length == 0 && Server is { } server) await ShowHomeAsync(server, _version);
                else ShowSearch();
            }

            private async Task ShowDetailAsync(MusicItem item)
            {
                if (Server is not { } server) return;
                _shown = item;
                _backButton.IsVisible = true;
                ClearResults();
                int version = _version;
                _status.Text = "Loading…";
                var detail = await source.DetailAsync(server, item);
                if (version != _version) return;
                _status.Text = string.Empty;
                if (detail == null)
                {
                    _results.Children.Add(Muted(NoAnswer));
                    return;
                }
                var shown = detail.Item;
                var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 4, 0, 20) };
                header.Children.Add(Art(shown.ImageUrl, HeaderArt, shown.Kind == "artist", IconFor(shown.Kind), version));
                var words = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 0, 0) };
                words.Children.Add(new TextBlock { Text = KindName(shown.Kind), FontSize = 13 });
                words.Children.Add(new ContentText
                {
                    Text = shown.Name, FontSize = 40, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap, MaxLines = 2,
                    TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 8)
                });
                if (detail.Info.Length > 0)
                    words.Children.Add(new ContentText { Text = Loc.Detail(detail.Info), Classes = { "muted" }, TextWrapping = TextWrapping.Wrap });
                Grid.SetColumn(words, 1);
                header.Children.Add(words);
                _results.Children.Add(header);
                _results.Children.Add(ActionRow(server, shown, detail));
                if (detail.Summary.Length > 0)
                    _results.Children.Add(new ContentText
                    {
                        Text = detail.Summary, Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, MaxLines = 4, TextTrimming = TextTrimming.WordEllipsis,
                        MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 24)
                    });

                if (shown.Kind == "artist")
                {
                    if (detail.Tracks.Count > 0)
                    {
                        _results.Children.Add(Heading("Popular tracks"));
                        for (int i = 0; i < detail.Tracks.Count; i++)
                            _results.Children.Add(TrackRow(detail.Tracks[i], i + 1, showArt: true, showAlbum: true, null, 0));
                        _results.Children.Add(new Border { Height = 24 });
                    }
                    foreach (var shelf in detail.Shelves) AddShelf(shelf, ShelfTracks);
                    return;
                }
                bool album = shown.Kind == "album";
                if (detail.Tracks.Count > 0)
                {
                    _results.Children.Add(SongHeader(showArt: !album, showAlbum: !album));
                    for (int i = 0; i < detail.Tracks.Count; i++)
                        _results.Children.Add(TrackRow(detail.Tracks[i], i + 1, showArt: !album, showAlbum: !album, shown, i, inAlbum: album));
                }
                else if (detail.Shelves.Count == 0) _results.Children.Add(Muted("There's nothing to play here."));
                foreach (var shelf in detail.Shelves)
                    _results.Children.Add(new StackPanel
                    {
                        Margin = new Thickness(0, detail.Tracks.Count > 0 ? 24 : 0, 0, 0),
                        Children = { shelf.Title.Length > 0 ? Heading(shelf.Title) : new Border(), CardGrid(shelf.Items) }
                    });
            }

            private static string KindName(string kind) => kind switch
            {
                "album" => "Album", "artist" => "Artist", "playlist" => "Playlist", "track" => "Track", "genre" => "Genre", "list" => "Browse", _ => "Mix"
            };

            private static StreamGeometry IconFor(string kind) => kind switch
            {
                "album" => Icons.Album, "artist" => Icons.Speaker, "playlist" or "mix" or "list" => Icons.Queue, _ => Icons.Music
            };

            private async Task PlayItemAsync(MusicItem item, bool shuffle = false)
            {
                if (item.Kind == "track") await PlayTrackAsync(item);
                else await PlayContextAsync(item, null, item.Name, shuffle);
            }

            private async Task PlayTrackAsync(MusicItem track)
            {
                if (Server is not { } server) return;
                if (track.AlbumId.Length > 0)
                {
                    await PlayContextAsync(source.AlbumOf(server, track), tracks => Math.Max(0, tracks.FindIndex(t => t.Id == track.Track?.Id || t.Id == track.Id)),
                        track.Name, false);
                    return;
                }
                if (track.Track is not { } entry) return;
                await PlayTracksAsync(new LibraryPage.PlaySource(server, source.PlayId(server, track), track.Name, 0, track.ImageUrl), [entry], 0);
            }

            private async Task PlayContextAsync(MusicItem context, Func<List<MediaEntry>, int>? startOf, string what, bool shuffle)
            {
                if (Server is not { } server) return;
                _status.Text = $"Loading {what}…";
                var tracks = await source.TracksAsync(server, context);
                _status.Text = string.Empty;
                if (tracks == null)
                {
                    await Dialogs.MessageAsync(window, NoAnswer, window._scale);
                    return;
                }
                if (tracks.Count == 0)
                {
                    await Dialogs.MessageAsync(window, $"{context.Name} has no tracks to play.", window._scale);
                    return;
                }
                int start = startOf?.Invoke(tracks) ?? 0;
                if (shuffle)
                {
                    tracks = tracks.OrderBy(_ => Random.Shared.Next()).ToList();
                    start = 0;
                }
                await PlayTracksAsync(new LibraryPage.PlaySource(server, source.PlayId(server, context), context.Name, start, context.ImageUrl), tracks, start);
            }

            private async Task PlayTracksAsync(LibraryPage.PlaySource play, List<MediaEntry> tracks, int start)
            {
                if (OnComputer) await window._library.PlayOnComputerAsync(play, tracks, start, _status);
                else await window._library.PlayLibraryTracksAsync(PlayerDevice, play, tracks, start, _status);
            }

            private async Task PlayMixAsync(MusicItem item)
            {
                if (Server is not { } server || source.MixOf(server, item) is not { } mix) return;
                await PlayContextAsync(mix, null, mix.Name, false);
            }

            private async Task<bool> SetFavoriteAsync(MusicItem item, bool favorite)
            {
                if (Server is not { } server) return false;
                if (await source.SetFavoriteAsync(server, item, favorite))
                {
                    _status.Text = favorite ? $"Added {item.Name} to your favourites" : $"Removed {item.Name} from your favourites";
                    return true;
                }
                await Dialogs.MessageAsync(window, $"Your {source.ServerName} didn't change the favourite.", window._scale);
                return false;
            }
        }
    }
}
