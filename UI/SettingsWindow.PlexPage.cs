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
        private sealed partial class PlexPage(SettingsWindow window)
        {
            private const string ThisComputer = "computer";
            private const string SignInText = "Sign in with Plex";
            private const int HubCards = 12, HubTracks = 6, SearchTracks = 8;
            private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(450);

            private readonly TextBlock _status = Subtitle();
            private readonly ComboBox _cboAmp = new() { Width = 200 };
            private readonly ComboBox _cboServer = new() { Width = 200, IsVisible = false };
            private readonly Button _btnSignOut = Pill("Sign out");
            private readonly Button _btnSignIn = Pill(SignInText, accent: true);
            private readonly Border _off = Card(null, Muted("Plex is switched off. Switch it on in Services, under Wiim Control - Plex."));
            private readonly Border _signIn = new();
            private readonly Grid _browser = new() { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 16, 0, 0) };
            private readonly TextBox _search = new()
            {
                Watermark = "Search your Plex music", Height = 48, CornerRadius = new CornerRadius(24), MaxWidth = 480,
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(4, 0, 16, 0)
            };
            private readonly Border _backButton = new();
            private readonly StackPanel _results = new() { Margin = new Thickness(0, 16, 0, 0) };
            private readonly ScrollViewer _scroll = new() { Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(-12, 0, 0, 0) };
            private readonly DispatcherTimer _typing = new() { Interval = TypingPause };
            private readonly Stack<PlexItem?> _history = new();
            private readonly List<Bitmap> _bitmaps = [];
            private CancellationTokenSource? _linking;
            private string _query = string.Empty;
            private List<PlexHub>? _lastResults;
            private PlexItem? _shown;
            private string? _startedFor;
            private int _version;
            private bool _pageShown;
            private bool _fillingServers;

            private MediaServer? Server => window._owner.PlexMusicServer;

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
                ToolTip.SetTip(_cboServer, "The Plex Media Server to play from");
                _cboServer.SelectionChanged += (_, _) =>
                {
                    if (_fillingServers || (_cboServer.SelectedItem as ComboBoxItem)?.Tag is not MediaServer server) return;
                    window._owner.SetPlexServer(server.Udn);
                    ShowState();
                };
                ToolTip.SetTip(_btnSignOut, "Remove your Plex sign-in from Wiim Control");
                _btnSignOut.Click += async (_, _) => await SignOutAsync();
                ToolTip.SetTip(_btnSignIn, "Opens Plex in your browser. Sign in there and allow Wiim Control");
                _btnSignIn.Click += async (_, _) => await SignInAsync();
                _btnSignIn.HorizontalAlignment = HorizontalAlignment.Left;
                _signIn.Classes.Add("card");
                _signIn.Child = new StackPanel
                {
                    Spacing = 12,
                    Children =
                    {
                        new TextBlock { Text = "Sign in to Plex", Classes = { "heading" } },
                        Muted("Sign in with your Plex account to browse and play the music on your Plex Media Server. " +
                              "Your browser opens the Plex sign-in page. After you allow Wiim Control there, your servers with a music library show up here."),
                        _btnSignIn
                    }
                };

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
                var page = window.Page("Plex", _status, [window.AppFullScreenButton(), bigPlayer, window.IdleBigPlayerButton(), _btnSignOut, _cboServer, _cboAmp], body,
                    scroll: false);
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
                var servers = window._owner.PlexServers.ToList();
                _fillingServers = true;
                try
                {
                    _cboServer.Items.Clear();
                    foreach (var server in servers) _cboServer.Items.Add(ComboItem(server, server.Name));
                    _cboServer.SelectedIndex = Server is { } current ? servers.FindIndex(s => s.Udn == current.Udn) : -1;
                }
                finally { _fillingServers = false; }
                _cboServer.IsVisible = servers.Count > 1;
            }

            private void ShowState()
            {
                bool on = window._owner.PlexEnabled;
                var server = Server;
                _off.IsVisible = !on;
                _signIn.IsVisible = on && server == null;
                _browser.IsVisible = on && server != null;
                _btnSignOut.IsVisible = on && server != null;
                FillServers();
                if (!on) _status.Text = "Switched off";
                else if (server == null && _linking == null) _status.Text = "Not signed in";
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

            private async Task SignInAsync()
            {
                if (_linking != null)
                {
                    _linking.Cancel();
                    return;
                }
                _linking = new CancellationTokenSource();
                _btnSignIn.Content = "Waiting for Plex… click to cancel";
                _status.Text = "Sign in to Plex in your browser and allow Wiim Control";
                PlexSignIn? result;
                try { result = await window._owner.SignInPlexAsync(_linking.Token); }
                catch (OperationCanceledException) { result = null; }
                finally
                {
                    _linking.Dispose();
                    _linking = null;
                    _btnSignIn.Content = SignInText;
                }
                if (result?.Problem is { } problem)
                {
                    _status.Text = string.Empty;
                    await Dialogs.MessageAsync(window, problem, window._scale);
                }
                else if (result != null)
                {
                    var added = window._owner.AddPlexServers(result.Servers);
                    if (added.Count > 0) window._owner.SetPlexServer(added[0].Udn);
                }
                ShowState();
            }

            private async Task SignOutAsync()
            {
                if (!await Dialogs.ConfirmAsync(window, "Sign out of Plex in Wiim Control? The music on your Plex server isn't touched, and you can sign in again at any time.",
                        window._scale)) return;
                window._owner.SignOutPlex();
                ClearResults();
                ShowState();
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
                if (Server is not { } server) return;
                _history.Clear();
                _shown = null;
                _backButton.IsVisible = false;
                _query = _search.Text?.Trim() ?? string.Empty;
                ClearResults();
                int version = _version;
                if (_query.Length == 0)
                {
                    await ShowHomeAsync(server, version);
                    return;
                }
                _status.Text = "Searching…";
                var results = await window._owner.PlexSearchAsync(server, _query);
                if (version != _version) return;
                _lastResults = results;
                ShowSearch();
            }

            private void ShowSearch()
            {
                _status.Text = string.Empty;
                if (_lastResults is not { } hubs)
                {
                    _results.Children.Add(Muted("Your Plex server didn't answer the search. Check that it's running and try again."));
                    return;
                }
                if (hubs.Count == 0)
                {
                    _results.Children.Add(Heading($"No results found for “{_query}”"));
                    _results.Children.Add(Muted("Check the spelling, or try fewer or different words."));
                    return;
                }
                foreach (var hub in hubs) AddHub(hub, SearchTracks);
            }

            private async Task ShowHomeAsync(MediaServer server, int version)
            {
                _status.Text = "Loading…";
                var hubs = await window._owner.PlexHomeAsync(server);
                if (version != _version) return;
                _status.Text = string.Empty;
                if (hubs == null)
                {
                    if (await window._owner.ReconnectPlexAsync(server) && version == _version)
                    {
                        await ShowHomeAsync(server, version);
                        return;
                    }
                    _results.Children.Add(Muted("Your Plex server didn't answer. Check that it's running and that this computer can reach it."));
                    return;
                }
                if (hubs.Count == 0)
                {
                    _results.Children.Add(Muted("Your Plex music library is empty."));
                    return;
                }
                foreach (var hub in hubs) AddHub(hub, HubTracks);
            }

            private void AddHub(PlexHub hub, int tracks)
            {
                if (hub.Title.Length > 0) _results.Children.Add(Heading(hub.Title));
                if (hub.Kind != "track")
                {
                    _results.Children.Add(CardGrid(hub.Items.Take(HubCards)));
                    return;
                }
                var rows = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };
                foreach (var track in hub.Items.Take(tracks)) rows.Children.Add(TrackRow(track, null, showArt: true, showAlbum: true, null, 0));
                _results.Children.Add(rows);
            }

            private async Task OpenAsync(PlexItem item)
            {
                if (item.Kind == "track") return;
                _history.Push(_shown);
                await ShowDetailAsync(item);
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

            private async Task ShowDetailAsync(PlexItem item)
            {
                if (Server is not { } server) return;
                _shown = item;
                _backButton.IsVisible = true;
                ClearResults();
                int version = _version;
                _status.Text = "Loading…";
                var detail = await window._owner.PlexDetailAsync(server, item);
                if (version != _version) return;
                _status.Text = string.Empty;
                if (detail == null)
                {
                    _results.Children.Add(Muted("Your Plex server didn't answer. Check that it's running and try again."));
                    return;
                }
                var shown = detail.Item;
                var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 4, 0, 20) };
                header.Children.Add(Art(shown.ImageUrl, HeaderArt, shown.Kind == "artist", IconFor(shown.Kind), version));
                var words = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 0, 0) };
                words.Children.Add(new TextBlock { Text = KindName(shown.Kind), FontSize = 13 });
                words.Children.Add(new TextBlock
                {
                    Text = shown.Name, FontSize = 40, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap, MaxLines = 2,
                    TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 8)
                });
                if (detail.Info.Length > 0)
                    words.Children.Add(new TextBlock { Text = detail.Info, Classes = { "muted" }, TextWrapping = TextWrapping.Wrap });
                Grid.SetColumn(words, 1);
                header.Children.Add(words);
                _results.Children.Add(header);
                _results.Children.Add(ActionRow(shown, detail));
                if (detail.Summary.Length > 0)
                    _results.Children.Add(new TextBlock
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
                    foreach (var hub in detail.Hubs) AddHub(hub, HubTracks);
                    return;
                }
                bool album = shown.Kind == "album";
                if (detail.Tracks.Count > 0)
                {
                    _results.Children.Add(SongHeader(showArt: !album, showAlbum: !album));
                    for (int i = 0; i < detail.Tracks.Count; i++)
                        _results.Children.Add(TrackRow(detail.Tracks[i], i + 1, showArt: !album, showAlbum: !album, shown, i,
                            inAlbum: album));
                }
                else if (detail.Hubs.Count == 0) _results.Children.Add(Muted("There are no tracks to play here."));
                foreach (var hub in detail.Hubs)
                    _results.Children.Add(new StackPanel
                    {
                        Margin = new Thickness(0, detail.Tracks.Count > 0 ? 24 : 0, 0, 0),
                        Children = { hub.Title.Length > 0 ? Heading(hub.Title) : new Border(), CardGrid(hub.Items) }
                    });
            }

            private static string KindName(string kind) => kind switch
            {
                "album" => "Album", "artist" => "Artist", "playlist" => "Playlist", "track" => "Track", _ => "Mix"
            };

            private static StreamGeometry IconFor(string kind) => kind switch
            {
                "album" => Icons.Album, "artist" => Icons.Speaker, "playlist" or "mix" => Icons.Queue, _ => Icons.Music
            };

            private async Task PlayItemAsync(PlexItem item, bool shuffle = false)
            {
                if (item.Kind == "track") await PlayTrackAsync(item);
                else await PlayContextAsync(item, null, item.Name, shuffle);
            }

            private async Task PlayTrackAsync(PlexItem track)
            {
                if (track.AlbumId.Length > 0)
                {
                    await PlayContextAsync(PlexAlbumOf(track), tracks => Math.Max(0, tracks.FindIndex(t => t.Id == track.Id)), track.Name, false);
                    return;
                }
                if (track.Track is not { } entry || Server is not { } server) return;
                await PlayTracksAsync(new LibraryPage.PlaySource(server, PlexPlayId(track with { Kind = "mix" }), track.Name, 0, track.ImageUrl), [entry], 0);
            }

            private async Task PlayContextAsync(PlexItem context, Func<List<MediaEntry>, int>? startOf, string what, bool shuffle)
            {
                if (Server is not { } server) return;
                _status.Text = $"Loading {what}…";
                var tracks = await window._owner.PlexTracksAsync(server, context);
                _status.Text = string.Empty;
                if (tracks == null)
                {
                    await Dialogs.MessageAsync(window, "Your Plex server didn't answer. Check that it's running and try again.", window._scale);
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
                await PlayTracksAsync(new LibraryPage.PlaySource(server, PlexPlayId(context), context.Name, shuffle ? 0 : start, context.ImageUrl), tracks, start);
            }

            private async Task PlayTracksAsync(LibraryPage.PlaySource source, List<MediaEntry> tracks, int start)
            {
                if (OnComputer) await window._library.PlayOnComputerAsync(source, tracks, start, _status);
                else await window._library.PlayLibraryTracksAsync(PlayerDevice, source, tracks, start, _status);
            }
        }
    }
}
