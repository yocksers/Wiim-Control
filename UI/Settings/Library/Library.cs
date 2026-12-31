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
        private sealed partial class LibraryPage(SettingsWindow window)
        {
            private const int LibraryPageSize = 200;

            private sealed record LibraryPlace(string FolderId, int Loaded, double Offset, string? OpenedId);

            private readonly Dictionary<int, LibraryPlace> _libraryPlaces = new();
            private readonly Dictionary<string, Border> _libraryRowsById = new();

            private readonly ComboBox _cboLibraryServer = new FitComboBox { PlaceholderText = "No music server" };
            private readonly ComboBox _cboLibraryAmp = new FitComboBox();
            private const double LibraryPathMinRoom = 360, LibraryStatusRoom = 150;
            private readonly TextBlock _lblLibraryStatus = new()
            {
                Classes = { "muted", "small" }, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            private readonly WrapPanel _libraryCrumbs = new() { VerticalAlignment = VerticalAlignment.Center };
            private readonly StackPanel _libraryRows = new();
            private readonly Button _btnLibraryPlayAll = Pill("Play all", accent: true);
            private readonly Button _btnLibraryMore = Pill("Load more");
            private readonly ScrollViewer _libraryScroll = new() { Padding = new Thickness(0, 0, 12, 0) };
            private readonly TextBox _txtLibrarySearch = new() { PlaceholderText = "Search for an artist, album or track", IsVisible = false };
            private (string Key, Task<List<MediaEntry>?> Search)? _librarySearch;
            private int _librarySearchCheck;
            private readonly List<(string Id, string Title)> _libraryPath = [];
            private readonly List<string> _libraryThumbnails = [];
            private readonly Dictionary<string, Task<Bitmap?>> _libraryArt = new();
            private List<MediaEntry> _libraryEntries = [];
            private int _libraryTotal;
            private int _libraryFolderVersion;
            private bool _librarySearched;
            private bool _libraryLoadFailed;
            private bool _libraryFilling;
            private bool _libraryPlaying;
            private int? _libraryMoreVersion;
            private bool _libraryAutoMoreFailed;

            private MediaServer? SelectedLibraryServer => (_cboLibraryServer.SelectedItem as ComboBoxItem)?.Tag as MediaServer;

            private static readonly object ThisComputer = new();
            private bool _fillingDevices;

            private bool OnComputer => (_cboLibraryAmp.SelectedItem as ComboBoxItem)?.Tag == ThisComputer;

            public void FillDevices()
            {
                bool local = window._owner.LibraryOnComputer;
                _fillingDevices = true;
                try
                {
                    window.FillAmpCombo(_cboLibraryAmp, AnyOtherDevice);
                    if (LocalPlayerSupported)
                    {
                        var item = ComboItem(ThisComputer, "This computer");
                        _cboLibraryAmp.Items.Add(item);
                        if (local || _cboLibraryAmp.SelectedIndex < 0) _cboLibraryAmp.SelectedItem = item;
                    }
                }
                finally { _fillingDevices = false; }
                window.ShowLibraryPlayer(AmpOf(_cboLibraryAmp), OnComputer);
            }

            public Control Build()
            {
                ToolTip.SetTip(_cboLibraryAmp, "The device to play on");
                _cboLibraryAmp.SelectionChanged += (_, _) =>
                {
                    if (_fillingDevices) return;
                    window._owner.LibraryOnComputer = OnComputer;
                    window.ShowLibraryPlayer(AmpOf(_cboLibraryAmp), OnComputer);
                };
                window._owner.LocalPlayerProblem += ShowLocalProblem;
                window.Closed += (_, _) => window._owner.LocalPlayerProblem -= ShowLocalProblem;
                ToolTip.SetTip(_cboLibraryServer, "The music server to browse");
                var add = PlusPill("Add");
                ToolTip.SetTip(add, "Find music servers and USB drives, or add a shared network folder (SMB), for example on a NAS or another computer");
                add.Click += (_, _) => window.ShowDropdown(add,
                [
                    DropdownAction("Find servers / USB", () => FindLibraryServersAsync(force: true)),
                    DropdownAction("Add shared folder", AddSharedFolderAsync)
                ]);
                ToolTip.SetTip(_btnRemoveShare, "Remove this server or shared folder from the list");
                _btnRemoveShare.Click += async (_, _) => await RemoveLibraryServerAsync();
                _btnRemoveShare.IsVisible = false;
                BuildUsbDriveButton();
                BuildLibraryViewControls();
                _cboLibraryServer.SelectionChanged += async (_, _) =>
                {
                    _btnRemoveShare.IsVisible = RemovableServer;
                    ShowUsbDriveButton();
                    if (_libraryFilling || SelectedLibraryServer is not { } server) return;
                    window._owner.SetLibraryServer(server.Udn);
                    await OpenLibraryRootAsync(server);
                };
                _btnLibraryPlayAll.Click += async (_, _) => await PlayLibraryFolderAsync();
                _btnLibraryMore.Click += async (_, _) => await LoadMoreLibraryAsync(auto: false);
                _libraryScroll.ScrollChanged += (_, _) =>
                {
                    MaybeLoadMoreLibrary();
                    LibraryTileArt.Update();
                };
                _btnLibraryPlayAll.IsVisible = _btnLibraryMore.IsVisible = false;
                _btnLibraryMore.Margin = new Thickness(0, 10, 0, 0);
                _btnLibraryMore.HorizontalAlignment = HorizontalAlignment.Center;

                var (refresh, _) = IconButton(Icons.Refresh);
                refresh.VerticalAlignment = VerticalAlignment.Center;
                ToolTip.SetTip(refresh, "Read this folder again from the server, for example after adding music");
                refresh.Click += async (_, _) =>
                {
                    refresh.IsEnabled = false;
                    try { await RefreshLibraryFolderAsync(); }
                    finally { refresh.IsEnabled = true; }
                };
                var top = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), Margin = new Thickness(0, 0, 0, 12)
                };
                top.Children.Add(_libraryCrumbs);
                top.Children.Add(_lblLibraryStatus);
                var actions = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center,
                    Children = { _cboLibraryView, _cboLibrarySort, BuildLibraryLayoutButton(), _btnLibraryPlayAll, BuildLibraryPinButton(), refresh }
                };
                Grid.SetColumn(actions, 2);
                top.Children.Add(actions);
                void FitPath()
                {
                    double room = Math.Max(0, top.Bounds.Width - actions.DesiredSize.Width - 12);
                    bool below = room < LibraryPathMinRoom;
                    _libraryCrumbs.MaxWidth = below ? room : room - LibraryStatusRoom;
                    Grid.SetRow(_lblLibraryStatus, below ? 1 : 0);
                    Grid.SetColumn(_lblLibraryStatus, below ? 0 : 1);
                    Grid.SetColumnSpan(_lblLibraryStatus, below ? 3 : 1);
                    _lblLibraryStatus.Margin = below ? new Thickness(4, 4, 0, 0) : new Thickness(12, 0);
                }
                top.SizeChanged += (_, _) => FitPath();
                actions.SizeChanged += (_, _) => FitPath();
                _lblLibraryStatus.PropertyChanged += (_, e) =>
                {
                    if (e.Property == TextBlock.TextProperty) ToolTip.SetTip(_lblLibraryStatus, _lblLibraryStatus.Text is { Length: > 0 } text ? text : null);
                };
                _libraryScroll.Content = new StackPanel { Children = { _libraryRows, _btnLibraryMore } };
                MakeSearchBox(_txtLibrarySearch, SearchLibraryAsync);
                ToolTip.SetTip(_txtLibrarySearch, "Search for an artist, album or track");
                var body = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), Children = { _libraryPinRow, top, _libraryScroll } };
                Grid.SetRow(top, 1);
                Grid.SetRow(_libraryScroll, 2);
                window.HostLibraryPlayer(body, 3);
                UpdateLibraryPins();

                Control? page = null;
                HookRoonStatus();
                HookOwnMusicServer(() => page?.IsVisible == true);
                page = window.Page("Browse", null,
                    [window.AppFullScreenButton(), window.IdleBigPlayerButton(), add, _btnRemoveShare, _btnUsbDrive, _cboLibraryAmp, _cboLibraryServer], body,
                    scroll: false, search: _txtLibrarySearch);
                page.PropertyChanged += async (_, e) =>
                {
                    if (e.Property != IsVisibleProperty || !page.IsVisible) return;
                    window.HostLibraryPlayer(body, 3);
                    window.ShowLibraryPlayer(AmpOf(_cboLibraryAmp), OnComputer);
                    _ = window.RefreshDeviceStatusesAsync();
                    if (!_librarySearched) await FindLibraryServersAsync(force: false);
                };
                window.Closed += (_, _) => ClearLibraryRows();
                window._idlePlayerDevices.Add(() => page.IsVisible && !OnComputer ? AmpOf(_cboLibraryAmp) : null);
                return page;
            }

            private Button FindServersButton()
            {
                var button = Pill("Find servers / USB");
                button.HorizontalAlignment = HorizontalAlignment.Left;
                button.Click += async (_, _) => await FindLibraryServersAsync(force: true);
                return button;
            }

            private Button AddShareButton()
            {
                var button = Pill("Add shared folder");
                button.Click += async (_, _) => await AddSharedFolderAsync();
                return button;
            }

            private static int LibraryPageSizeOf(MediaServer server) => server.IsShare ? int.MaxValue : LibraryPageSize;

            private Task<BrowsePage?> BrowseLibraryAsync(MediaServer server, string id, int start, int count, bool fresh = false) =>
                !server.IsRoon && ParseSortedLibraryId(id) is { Sort: not LibrarySort.Server } sorted ? SortedLibraryPageAsync(server, sorted.Sort, sorted.Id, start, count, fresh)
                : !server.IsRoon && IsLibrarySearch(id) ? SearchLibraryPageAsync(server, id[LibrarySearchPrefix.Length..], start, count, fresh)
                : server.IsRoon ? window._owner.RoonBrowseAsync(RoonPath, start, count)
                : LibraryViewOf(id) is { } view ? window._owner.BrowseLibraryViewAsync(server, view, start, count)
                : server.IsShare ? window._owner.BrowseShareAsync(server, id, start, count, fresh)
                : server.IsEmbyJellyfin ? window._owner.BrowseEmbyAsync(server, id, start, count)
                : server.IsPlex ? window._owner.BrowsePlexAsync(server, id, start, count)
                : server.IsLyrion ? Lms.BrowseAsync(server, id, start, count)
                : UpnpOrUsbBrowseAsync(server, id, start, count);

            private async Task<BrowsePage?> UpnpOrUsbBrowseAsync(MediaServer server, string id, int start, int count) =>
                HideUsbExtras(server, id, await Upnp.BrowseAsync(server, id, start, count));

            private async Task FindLibraryServersAsync(bool force)
            {
                _librarySearched = true;
                var servers = window._owner._mediaServers;
                if (force || servers is not { Count: > 0 })
                {
                    _lblLibraryStatus.Text = "Looking for music servers…";
                    var upnp = Upnp.DiscoverMediaServersAsync(TimeSpan.FromSeconds(3));
                    var lyrion = Lms.DiscoverAsync(TimeSpan.FromSeconds(3));
                    var roon = RoonConnection.DiscoverAsync(TimeSpan.FromSeconds(3));
                    await Task.WhenAll(upnp, lyrion, roon);
                    servers = upnp.Result.Concat(lyrion.Result)
                        .Concat(roon.Result.Select(c => new MediaServer($"Roon · {c.Name}", $"roon:{c.UniqueId}", $"{c.Host}:{c.Port}", string.Empty,
                            c.Host == "127.0.0.1", IsRoon: true)))
                        .OrderBy(s => s.OnThisComputer ? 0 : 1)
                        .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
                        .ToList();
                    window._owner._mediaServers = servers;
                }
                servers = await WithUsbDrivesAsync(window._owner.ShareServers.Concat(window._owner.WithOwnMusicServer(servers)).ToList());
                string selected = SelectedLibraryServer?.Udn ?? window._owner.LibraryServer;
                _libraryFilling = true;
                _cboLibraryServer.Items.Clear();
                foreach (var s in servers) _cboLibraryServer.Items.Add(ComboItem(s, s.Name));
                int index = servers.FindIndex(s => s.Udn == selected);
                _cboLibraryServer.SelectedIndex = index >= 0 ? index : servers.Count > 0 ? 0 : -1;
                _libraryFilling = false;
                _btnRemoveShare.IsVisible = RemovableServer;
                ShowUsbDriveButton();

                if (SelectedLibraryServer is not { } server)
                {
                    _librarySearchCheck++;
                    _txtLibrarySearch.IsVisible = false;
                    HideLibraryViews();
                    ClearLibraryRows();
                    _libraryPath.Clear();
                    UpdateLibraryCrumbs();
                    _lblLibraryStatus.Text = "No music server found";
                    _libraryRows.Children.Add(Muted(
                        "No music servers were found on your network. Start a DLNA/UPnP media server, for example Windows Media Player " +
                        "media streaming, MinimServer, Plex, Jellyfin or a NAS media server, a Lyrion Music Server or Roon, and click Find servers / USB. " +
                        "You can also click Add shared folder to play music from a shared network folder. " +
                        "Plex, Emby and Jellyfin have their own pages under Music Services."));
                    _libraryRows.Children.Add(new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 6, 0, 0), Children = { FindServersButton(), AddShareButton() }
                    });
                    return;
                }
                window._owner.SetLibraryServer(server.Udn);
                await OpenLibraryRootAsync(server);
            }

            private void HookOwnMusicServer(Func<bool> visible)
            {
                var owner = window._owner;
                async void ServerChanged()
                {
                    _librarySearched = false;
                    if (visible()) await FindLibraryServersAsync(force: false);
                }
                async void MusicChanged()
                {
                    if (SelectedLibraryServer?.Udn != OwnMusicServerUdn) return;
                    if (SelectedLibraryServer is { } own) _ = ShowLibraryViewsAsync(own);
                    if (_libraryPath.Count > 0) await RefreshLibraryFolderAsync();
                }
                owner.MusicServerChanged += ServerChanged;
                owner.MusicLibraryChanged += MusicChanged;
                window.Closed += (_, _) =>
                {
                    owner.MusicServerChanged -= ServerChanged;
                    owner.MusicLibraryChanged -= MusicChanged;
                };
            }

            private Task OpenLibraryRootAsync(MediaServer server) => OpenLibraryPathAsync(server, [("0", server.Name)]);

            private async Task OpenLibraryPathAsync(MediaServer server, List<(string Id, string Title)> path)
            {
                if (server.UsbPending)
                {
                    ShowUsbNotScanned(server);
                    return;
                }
                if (server.IsRoon) window._owner.UseRoonCore(server.ContentDirectoryUrl);
                _ = ShowLibrarySearchAsync(server);
                _ = ShowLibraryViewsAsync(server);
                _librarySorted.Clear();
                _libraryPath.Clear();
                _libraryPlaces.Clear();
                _libraryPath.AddRange(path);
                await LoadLibraryFolderAsync();
            }

            private void SaveLibraryPlace(int depth, string? openedId)
            {
                if (depth < 1 || depth != _libraryPath.Count) return;
                int level = depth - 1;
                foreach (int deeper in _libraryPlaces.Keys.Where(k => k >= level).ToList()) _libraryPlaces.Remove(deeper);
                _libraryPlaces[level] = new LibraryPlace(_libraryPath[level].Id, _libraryEntries.Count, _libraryScroll.Offset.Y, openedId);
            }

            private Task RefreshLibraryFolderAsync()
            {
                SaveLibraryPlace(_libraryPath.Count, null);
                return LoadLibraryFolderAsync(fresh: true);
            }

            private async Task OpenLibraryFolderAsync(MediaEntry folder, int depth)
            {
                SaveLibraryPlace(depth, folder.Id);
                if (IsRoonInput(folder) && await OpenRoonInputAsync(folder, depth)) return;
                if (_libraryPath.Count > depth) _libraryPath.RemoveRange(depth, _libraryPath.Count - depth);
                _libraryPath.Add((folder.Id, folder.Title));
                await LoadLibraryFolderAsync();
            }

            private async Task LoadLibraryFolderAsync(bool fresh = false)
            {
                if (SelectedLibraryServer is not { } server || _libraryPath.Count == 0) return;
                int version = ++_libraryFolderVersion;
                _libraryLoadingVersion = version;
                int level = _libraryPath.Count - 1;
                LibraryPlace? place = _libraryPlaces.Remove(level, out var saved) && saved.FolderId == _libraryPath[level].Id ? saved : null;
                foreach (int deeper in _libraryPlaces.Keys.Where(k => k > level).ToList()) _libraryPlaces.Remove(deeper);
                UpdateLibraryCrumbs();
                _lblLibraryStatus.Text = "Loading…";
                int count = Math.Max(LibraryPageSizeOf(server), place?.Loaded ?? 0);
                var page = await BrowseLibraryAsync(server, CurrentLibraryFolderId, 0, count, fresh);
                if (version != _libraryFolderVersion) return;

                _libraryLoadFailed = page == null;
                ClearLibraryRows();
                _libraryAutoMoreFailed = false;
                _btnLibraryMore.Content = "Load more";
                _btnLibraryMore.IsEnabled = true;
                _libraryScroll.Offset = default;
                if (page == null && server.IsRoon && window._owner.RoonStatus == RoonState.WaitingForApproval)
                {
                    ShowRoonApprovalHint();
                    return;
                }
                if (page == null && server.IsShare && await AskSharedFolderLoginAsync(server))
                {
                    await LoadLibraryFolderAsync();
                    return;
                }
                bool search = !server.IsRoon && IsLibrarySearch(_libraryPath[^1].Id);
                if (page == null && search)
                {
                    _libraryEntries = [];
                    _libraryTotal = 0;
                    _lblLibraryStatus.Text = "Couldn't search";
                    _libraryRows.Children.Add(Muted("The music server didn't answer the search. Check that it's running and try again."));
                    UpdateLibraryButtons();
                    return;
                }
                if (page == null)
                {
                    _libraryEntries = [];
                    _libraryTotal = 0;
                    _lblLibraryStatus.Text = "Couldn't read this folder";
                    _libraryRows.Children.Add(Muted(server.IsShare
                        ? "The shared folder couldn't be opened. Check that the computer or NAS is switched on and that the user name and password still work."
                        : "The music server didn't answer. Check that it's running, then click Find servers / USB."));
                    if (!server.IsShare) _libraryRows.Children.Add(FindServersButton());
                    UpdateLibraryButtons();
                    return;
                }
                _libraryEntries = [];
                _libraryTotal = page.Total;
                AddLibraryEntries(page.Entries);
                if (_libraryRows.Children.Count == 0)
                    _libraryRows.Children.Add(Muted(search ? $"Nothing was found for “{_libraryPath[^1].Id[LibrarySearchPrefix.Length..]}”." : "This folder is empty."));
                if (place != null) await RestoreLibraryPlaceAsync(server, place);
            }

            private bool LibraryLoadingMore => _libraryMoreVersion == _libraryFolderVersion;

            private void MaybeLoadMoreLibrary()
            {
                if (LibraryLoadingMore || _libraryAutoMoreFailed || !_btnLibraryMore.IsVisible) return;
                if (_libraryScroll.Offset.Y + _libraryScroll.Viewport.Height < _libraryScroll.Extent.Height - 800) return;
                _ = LoadMoreLibraryAsync(auto: true);
            }

            private async Task RestoreLibraryPlaceAsync(MediaServer server, LibraryPlace place)
            {
                int version = _libraryFolderVersion;
                _libraryMoreVersion = version;
                try
                {
                    while (_libraryEntries.Count < place.Loaded && _libraryEntries.Count < _libraryTotal)
                    {
                        var more = await BrowseLibraryAsync(server, CurrentLibraryFolderId, _libraryEntries.Count, LibraryPageSizeOf(server));
                        if (version != _libraryFolderVersion || more == null) return;
                        _libraryTotal = more.Entries.Count == 0 ? _libraryEntries.Count : more.Total;
                        AddLibraryEntries(more.Entries);
                    }
                }
                finally
                {
                    if (_libraryMoreVersion == version) _libraryMoreVersion = null;
                }
                if (version != _libraryFolderVersion) return;
                _libraryScroll.UpdateLayout();
                _libraryScroll.Offset = new Vector(0, place.Offset);
                _libraryScroll.UpdateLayout();
                if (place.OpenedId == null || !_libraryRowsById.TryGetValue(place.OpenedId, out var row)) return;
                if (row.TranslatePoint(default, _libraryRows) is { } top)
                {
                    double viewport = _libraryScroll.Viewport.Height, offset = _libraryScroll.Offset.Y;
                    if (top.Y < offset || top.Y + row.Bounds.Height > offset + viewport)
                        _libraryScroll.Offset = new Vector(0, Math.Max(0, top.Y - (viewport - row.Bounds.Height) / 2));
                }
                row.Background = Palette.CardActive;
                DispatcherTimer.RunOnce(() =>
                {
                    if (version == _libraryFolderVersion) row.Background = row.IsPointerOver ? Palette.Card : Brushes.Transparent;
                }, TimeSpan.FromSeconds(1.5));
            }

            private async Task LoadMoreLibraryAsync(bool auto)
            {
                if (SelectedLibraryServer is not { } server || _libraryPath.Count == 0 || LibraryLoadingMore) return;
                if (!auto) _libraryAutoMoreFailed = false;
                int version = _libraryFolderVersion;
                _libraryMoreVersion = version;
                _btnLibraryMore.IsEnabled = false;
                _btnLibraryMore.Content = "Loading more…";
                try
                {
                    var page = await BrowseLibraryAsync(server, CurrentLibraryFolderId, _libraryEntries.Count, LibraryPageSizeOf(server));
                    if (version != _libraryFolderVersion) return;
                    if (page == null)
                    {
                        _libraryAutoMoreFailed = true;
                        _btnLibraryMore.Content = "Couldn't load more. Try again";
                        return;
                    }
                    _btnLibraryMore.Content = "Load more";
                    _libraryTotal = page.Total;
                    if (page.Entries.Count == 0) _libraryTotal = _libraryEntries.Count;
                    AddLibraryEntries(page.Entries);
                }
                finally
                {
                    if (_libraryMoreVersion == version)
                    {
                        _libraryMoreVersion = null;
                        _btnLibraryMore.IsEnabled = true;
                    }
                }
            }
        }
    }
}
