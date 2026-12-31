using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class RadioPage(SettingsWindow window)
        {
            private const string RadioFavorites = "favorites", RadioLocal = "local", RadioPopular = "popular",
                RadioParadise = "paradise", RadioCountries = "countries", RadioSearch = "search";

            private const double RadioSearchWidth = 300, RadioGenresWidth = 420;

            private readonly ComboBox _cboRadioAmp = new FitComboBox();
            private readonly TextBlock _lblRadioStatus = Subtitle();
            private readonly TextBlock _lblRadioResults = new() { Classes = { "heading" }, Margin = new Thickness(8, 0, 0, 8), IsVisible = false };
            private readonly StackPanel _radioResults = new();
            private readonly TilePanel _radioGrid = new();
            private readonly ScrollViewer _radioScroll = new() { Padding = new Thickness(0, 0, 12, 0) };
            private readonly Button _btnRadioMore = Pill("Show more");
            private readonly TextBox _txtRadioSearch = new() { PlaceholderText = "Search stations", Width = RadioSearchWidth, Margin = new Thickness(0, 0, 8, 8) };
            private readonly Dictionary<string, Button> _radioPills = new();
            private readonly Button _btnRadioGenre = Pill(string.Empty);
            private readonly TextBlock _lblRadioGenre = new() { Text = "Genre", VerticalAlignment = VerticalAlignment.Center };
            private readonly List<Bitmap> _radioBitmaps = [];
            private readonly List<(RadioStation Station, PathIcon Star)> _radioStars = [];
            private readonly List<(RadioStation Station, Control Row)> _radioRows = [];
            private string _radioCategory = string.Empty;
            private string _radioQuery = string.Empty;
            private int _radioOffset;
            private int _radioVersion;
            private int _radioArtVersion;
            private TileArt? _tileArt;
            private bool _radioLoaded;
            private bool _radioPlaying;

            private static readonly object ThisComputer = new();
            private bool _fillingDevices;

            private string RadioCountryName => RadioDirectory.CountryName(window._owner.RadioCountryCode);

            private bool OnComputer => (_cboRadioAmp.SelectedItem as ComboBoxItem)?.Tag == ThisComputer;

            public void FillDevices()
            {
                _fillingDevices = true;
                try
                {
                    window.FillAmpCombo(_cboRadioAmp, AnyOtherDevice);
                    if (LocalPlayerSupported)
                    {
                        var item = ComboItem(ThisComputer, "This computer");
                        _cboRadioAmp.Items.Add(item);
                        if (window._owner.RadioOnComputer || _cboRadioAmp.SelectedIndex < 0) _cboRadioAmp.SelectedItem = item;
                    }
                }
                finally { _fillingDevices = false; }
            }

            public Control Build()
            {
                ToolTip.SetTip(_cboRadioAmp, "The device to play on");
                _cboRadioAmp.SelectionChanged += (_, _) =>
                {
                    if (!_fillingDevices) window._owner.RadioOnComputer = OnComputer;
                };
                MakeSearchBox(_txtRadioSearch, SearchRadioAsync);
                ToolTip.SetTip(_txtRadioSearch, "Search stations by name, for example DR P1 or BBC");

                var choices = new WrapPanel { Children = { _txtRadioSearch } };
                foreach (var (key, label) in new[]
                         {
                             (RadioFavorites, "Favourites"), (RadioLocal, "Local"), (RadioPopular, "Popular"),
                             (RadioParadise, "Radio Paradise"), (RadioCountries, "By country")
                         })
                    choices.Children.Add(RadioPill(key, label));
                choices.Children.Add(BuildGenreButton());

                var layout = window.LayoutButton(() => window._owner.RadioTiles, tiles =>
                {
                    window._owner.RadioTiles = tiles;
                    RebuildStations();
                });
                layout.VerticalAlignment = VerticalAlignment.Top;
                var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 12, 6), Children = { choices, layout } };
                Grid.SetColumn(layout, 1);

                _btnRadioMore.Margin = new Thickness(0, 10, 0, 0);
                _btnRadioMore.HorizontalAlignment = HorizontalAlignment.Center;
                _btnRadioMore.IsVisible = false;
                _btnRadioMore.Click += async (_, _) => await LoadRadioPageAsync(append: true);

                var source = Muted("Stations come from radio-browser.info, a free directory run by the community. " +
                                   "Click the star next to a station to keep it in Favourites.");
                source.Margin = new Thickness(8, 12, 0, 6);
                _radioScroll.Content = new StackPanel { Children = { _lblRadioResults, _radioResults, _btnRadioMore, source } };
                _radioScroll.ScrollChanged += (_, _) => StationTiles.Update();
                var body = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { top, _radioScroll } };
                Grid.SetRow(_radioScroll, 1);

                var host = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Children = { body } };
                var page = window.Page("Radio", _lblRadioStatus, [BuildStreamButton(), _cboRadioAmp], host, scroll: false);
                window.HookPlayerBar(page, host, _cboRadioAmp, () => OnComputer);
                page.PropertyChanged += async (_, e) =>
                {
                    if (e.Property != IsVisibleProperty || !page.IsVisible || _radioLoaded) return;
                    _radioLoaded = true;
                    await ShowRadioCategoryAsync(window._owner.RadioFavorites.Count > 0 ? RadioFavorites : RadioLocal);
                };
                window.Closed += (_, _) => ClearRadioResults();
                return page;
            }

            private TileArt StationTiles => _tileArt ??= new TileArt(window._owner, _radioScroll);

            private Button BuildGenreButton()
            {
                _btnRadioGenre.Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 6,
                    Children =
                    {
                        _lblRadioGenre,
                        new PathIcon { Data = Icons.ChevronDown, Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center }
                    }
                };
                _btnRadioGenre.Margin = new Thickness(0, 0, 6, 8);
                ToolTip.SetTip(_btnRadioGenre, "Choose a genre");
                var genres = new WrapPanel { Width = RadioGenresWidth, Margin = new Thickness(6, 6, 0, 0) };
                var popup = window.ScaledPopup(genres);
                var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft, Content = popup };
                flyout.Opening += (_, _) => popup.Scale = window._scale;
                foreach (var (label, tag) in RadioDirectory.Genres)
                {
                    var pill = RadioPill("tag:" + tag, label);
                    pill.Click += (_, _) => flyout.Hide();
                    genres.Children.Add(pill);
                }
                _btnRadioGenre.Flyout = flyout;
                return _btnRadioGenre;
            }

            private Button RadioPill(string key, string label)
            {
                var pill = Pill(label);
                pill.Margin = new Thickness(0, 0, 6, 8);
                pill.Click += async (_, _) => await ShowRadioCategoryAsync(key);
                _radioPills[key] = pill;
                return pill;
            }

            private string RadioTitle(string category) => category switch
            {
                RadioLocal => $"Local stations in {RadioCountryName}",
                RadioSearch => $"Results for “{_radioQuery}”",
                _ when category.StartsWith("country:", StringComparison.Ordinal) => $"Stations in {RadioDirectory.CountryName(category[8..])}",
                _ => string.Empty
            };

            private async Task SearchRadioAsync()
            {
                string query = _txtRadioSearch.Text?.Trim() ?? string.Empty;
                if (query.Length == 0) return;
                _radioQuery = query;
                await ShowRadioCategoryAsync(RadioSearch);
            }

            private async Task ShowRadioCategoryAsync(string category)
            {
                if (category != _radioCategory || category == RadioSearch) _radioScroll.Offset = default;
                _radioCategory = category;
                string pill = category.StartsWith("country:", StringComparison.Ordinal) ? RadioCountries : category;
                foreach (var (key, button) in _radioPills) button.Classes.Set("accent", key == pill);
                bool genre = category.StartsWith("tag:", StringComparison.Ordinal);
                _btnRadioGenre.Classes.Set("accent", genre);
                _lblRadioGenre.Text = genre ? RadioDirectory.Genres.First(g => g.Tag == category[4..]).Label : "Genre";
                _lblRadioResults.Text = RadioTitle(category);
                _lblRadioResults.IsVisible = _lblRadioResults.Text.Length > 0;
                _radioOffset = 0;

                switch (category)
                {
                    case RadioFavorites:
                        ClearRadioResults();
                        AddStations(window._owner.RadioFavorites);
                        if (window._owner.RadioFavorites.Count == 0)
                            _radioResults.Children.Add(Muted("No favourites yet. Click the star next to a station to add it here."));
                        _lblRadioStatus.Text = string.Empty;
                        return;
                    case RadioParadise:
                        ClearRadioResults();
                        AddStations(RadioDirectory.RadioParadise);
                        _lblRadioStatus.Text = string.Empty;
                        return;
                    case RadioCountries:
                        await ShowRadioCountriesAsync();
                        return;
                    default:
                        await LoadRadioPageAsync(append: false);
                        return;
                }
            }

            private Task<List<RadioStation>?> QueryRadio(string category, int offset)
            {
                return category switch
                {
                    RadioLocal => RadioDirectory.SearchAsync(country: window._owner.RadioCountryCode, offset: offset),
                    RadioPopular => RadioDirectory.SearchAsync(offset: offset),
                    RadioSearch => RadioDirectory.SearchAsync(name: _radioQuery, offset: offset),
                    _ when category.StartsWith("tag:", StringComparison.Ordinal) => RadioDirectory.SearchAsync(tag: category[4..], offset: offset),
                    _ when category.StartsWith("country:", StringComparison.Ordinal) => RadioDirectory.SearchAsync(country: category[8..], offset: offset),
                    _ => Task.FromResult<List<RadioStation>?>([])
                };
            }

            private async Task LoadRadioPageAsync(bool append)
            {
                int version = append ? _radioVersion : ClearRadioResults();
                int offset = append ? _radioOffset + RadioDirectory.PageSize : 0;
                string category = _radioCategory;
                _btnRadioMore.IsEnabled = false;
                _lblRadioStatus.Text = "Loading stations…";
                var stations = await QueryRadio(category, offset);
                _btnRadioMore.IsEnabled = true;
                if (version != _radioVersion) return;
                _lblRadioStatus.Text = string.Empty;
                if (stations == null)
                {
                    if (!append) _radioResults.Children.Add(Muted("Couldn't reach the station directory. Check the internet connection and try again."));
                    return;
                }
                _radioOffset = offset;
                AddStations(stations);
                _btnRadioMore.IsVisible = stations.Count == RadioDirectory.PageSize;
                if (!append && stations.Count == 0) _radioResults.Children.Add(Muted("No stations found."));
            }

            private async Task ShowRadioCountriesAsync()
            {
                int version = ClearRadioResults();
                _lblRadioStatus.Text = "Loading countries…";
                var countries = await RadioDirectory.GetCountriesAsync();
                if (version != _radioVersion) return;
                _lblRadioStatus.Text = string.Empty;
                if (countries == null)
                {
                    _radioResults.Children.Add(Muted("Couldn't reach the station directory. Check the internet connection and try again."));
                    return;
                }
                var grid = new WrapPanel();
                foreach (var country in countries)
                {
                    var text = new StackPanel
                    {
                        VerticalAlignment = VerticalAlignment.Center,
                        Children =
                        {
                            new TextBlock { Text = country.Name, TextTrimming = TextTrimming.CharacterEllipsis },
                            new TextBlock
                            {
                                Text = string.Create(CultureInfo.InvariantCulture, $"{country.Stations} stations"), Classes = { "muted", "small" }
                            }
                        }
                    };
                    var tile = new Border
                    {
                        Width = 210, Padding = new Thickness(10, 6), Margin = new Thickness(0, 0, 6, 6), CornerRadius = new CornerRadius(8),
                        Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), Child = text
                    };
                    tile.PointerEntered += (_, _) => tile.Background = Palette.Input;
                    tile.PointerExited += (_, _) => tile.Background = Brushes.Transparent;
                    tile.Tapped += async (_, _) => await ShowRadioCategoryAsync("country:" + country.Code);
                    grid.Children.Add(tile);
                }
                _radioResults.Children.Add(grid);
            }

            private int ClearRadioResults()
            {
                RemoveStations();
                _btnRadioMore.IsVisible = false;
                return ++_radioVersion;
            }

            private void RemoveStations()
            {
                StationTiles.Clear();
                _radioGrid.Children.Clear();
                _radioResults.Children.Clear();
                foreach (var bitmap in _radioBitmaps) bitmap.Dispose();
                _radioBitmaps.Clear();
                _radioStars.Clear();
                _radioRows.Clear();
                _radioArtVersion++;
            }

            private void AddStations(IEnumerable<RadioStation> stations)
            {
                bool tiles = window._owner.RadioTiles;
                foreach (var station in stations)
                    if (!_radioRows.Any(r => r.Station.Url == station.Url)) _radioRows.Add((station, tiles ? StationTile(station) : StationRow(station)));
                _radioRows.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Station.Name.Trim(), b.Station.Name.Trim()));
                _radioGrid.Children.Clear();
                _radioResults.Children.Clear();
                Panel host = _radioResults;
                if (tiles) _radioResults.Children.Add(host = _radioGrid);
                foreach (var (_, row) in _radioRows) host.Children.Add(row);
                StationTiles.Queue();
            }

            private void RebuildStations()
            {
                if (_radioRows.Count == 0) return;
                var content = (Visual)_radioScroll.Content!;
                double offset = _radioScroll.Offset.Y;
                var stations = _radioRows.Select(r => r.Station).ToList();
                string? top = offset > 0
                    ? _radioRows.FirstOrDefault(r => r.Row.TranslatePoint(new Point(0, r.Row.Bounds.Height / 2), content) is { } p && p.Y >= offset).Station?.Url
                    : null;
                RemoveStations();
                AddStations(stations);
                _radioScroll.UpdateLayout();
                _radioScroll.Offset = _radioRows.FirstOrDefault(r => r.Station.Url == top).Row?.TranslatePoint(default, content) is { } place
                    ? new Vector(0, place.Y)
                    : default;
            }

            private Border StationTile(RadioStation station)
            {
                var (cover, art, icon) = TileCoverOf(Icons.Radio, Stretch.Uniform, plays: true);
                var text = StationText(station);
                text.Background = Brushes.Transparent;
                foreach (Control part in new Control[] { cover, text })
                {
                    ToolTip.SetTip(part, $"Play {station.Name}");
                    part.Tapped += async (_, _) => await PlayStationAsync(station);
                }
                var view = TileView(cover, text, StationStar(station));
                if (station.ArtUrl.Length > 0) StationTiles.Add(view, art, icon, station.ArtUrl, station.ArtUrl);
                return view;
            }

            private static StackPanel StationText(RadioStation station)
            {
                var text = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { new ContentText { Text = station.Name, TextTrimming = TextTrimming.CharacterEllipsis } }
                };
                if (station.Detail.Length > 0)
                    text.Children.Add(new ContentText { Text = station.Detail, Classes = { "muted", "small" }, TextTrimming = TextTrimming.CharacterEllipsis });
                return text;
            }

            private Button StationStar(RadioStation station)
            {
                var (star, starIcon) = IconButton(window._owner.IsRadioFavorite(station) ? Icons.StarFilled : Icons.Star);
                ToolTip.SetTip(star, "Add to or remove from Favourites");
                _radioStars.Add((station, starIcon));
                star.Click += (_, _) =>
                {
                    bool favorite = !window._owner.IsRadioFavorite(station);
                    window._owner.SetRadioFavorite(station, favorite);
                    foreach (var (_, i) in _radioStars.Where(s => s.Station.Url == station.Url))
                        i.Data = favorite ? Icons.StarFilled : Icons.Star;
                    if (_radioCategory == RadioFavorites) _ = ShowRadioCategoryAsync(RadioFavorites);
                };
                return star;
            }

            private Control StationRow(RadioStation station)
            {
                var icon = new PathIcon
                {
                    Data = Icons.Radio, Width = 20, Height = 20, Foreground = Palette.TextMuted,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                };
                var art = new Image { Stretch = Stretch.Uniform, IsVisible = false };
                var picture = new Border
                {
                    Width = 40, Height = 40, CornerRadius = new CornerRadius(6), ClipToBounds = true, Background = Palette.Input,
                    Child = new Panel { Children = { icon, art } }
                };
                var text = StationText(station);
                text.Margin = new Thickness(12, 0);
                var star = StationStar(station);

                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
                grid.Children.Add(picture);
                Grid.SetColumn(text, 1);
                grid.Children.Add(text);
                Grid.SetColumn(star, 2);
                grid.Children.Add(star);

                var row = new Border
                {
                    Child = grid, Padding = new Thickness(6, 5), CornerRadius = new CornerRadius(8), Background = Brushes.Transparent,
                    Cursor = new Cursor(StandardCursorType.Hand)
                };
                ToolTip.SetTip(row, $"Play {station.Name}");
                row.PointerEntered += (_, _) => row.Background = Palette.Input;
                row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
                row.Tapped += async (_, e) =>
                {
                    if (e.Source is Visual v && (v as Button ?? v.FindAncestorOfType<Button>()) != null) return;
                    await PlayStationAsync(station);
                };
                if (station.ArtUrl.Length > 0) _ = LoadStationArtAsync(station.ArtUrl, art, icon, _radioArtVersion);
                return row;
            }

            private async Task LoadStationArtAsync(string url, Image art, PathIcon icon, int version)
            {
                var bitmap = await window._owner.LoadThumbnailAsync(url, 80, () => version == _radioArtVersion);
                if (bitmap == null) return;
                if (version != _radioArtVersion)
                {
                    bitmap.Dispose();
                    return;
                }
                _radioBitmaps.Add(bitmap);
                art.Source = bitmap;
                art.IsVisible = true;
                icon.IsVisible = false;
            }

            private async Task PlayStationAsync(RadioStation station)
            {
                if (OnComputer)
                {
                    PlayStationOnComputer(station);
                    return;
                }
                if (AmpOf(_cboRadioAmp) is not { } ip)
                {
                    await Dialogs.MessageAsync(window, "Add a WiiM device on the Devices page first.", window._scale);
                    return;
                }
                if (_radioPlaying) return;
                string target = window.TargetOf(ip);
                if (await window.RefuseLockedAsync(ip, target)) return;
                _lblRadioStatus.Text = $"Starting {station.Name}…";
                _radioPlaying = true;
                bool played;
                try { played = await window._owner.PlayStationAsync(target, station); }
                finally { _radioPlaying = false; }
                if (!played)
                {
                    _lblRadioStatus.Text = string.Empty;
                    await Dialogs.MessageAsync(window, "The device didn't start the station. Check that it's switched on and reachable.", window._scale);
                    return;
                }
                window._owner.AddRecent(new RecentItem(station.Name, station.Detail, station.ArtUrl, DateTime.Now, station, null));
                string name = window.DeviceName(target);
                _lblRadioStatus.Text = $"Playing {station.Name} on {name}";
                await Task.Delay(2000);
                _ = window._owner.RefreshNowPlayingAsync();
                if (window.IsVisible) await window.RefreshDeviceStatusesAsync();
            }

            private void PlayStationOnComputer(RadioStation station)
            {
                if (!window._owner.PlayStationLocally(station))
                {
                    _lblRadioStatus.Text = string.Empty;
                    _ = Dialogs.MessageAsync(window, "This computer couldn't start the station.", window._scale);
                    return;
                }
                window._owner.AddRecent(new RecentItem(station.Name, station.Detail, station.ArtUrl, DateTime.Now, station, null));
                _lblRadioStatus.Text = $"Playing {station.Name} on this computer";
            }
        }
    }
}
