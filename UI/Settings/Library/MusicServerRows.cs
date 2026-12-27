using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class MusicServerPage
        {
            private static readonly IBrush White = new SolidColorBrush(Color.Parse("#FFFFFF"));
            private static readonly IBrush Black = new SolidColorBrush(Color.Parse("#000000"));
            private const double CardWidth = 176, CardArt = 152, HeaderArt = 192, RowArt = 40;

            private static Control Heading(string text, Action? showAll = null)
            {
                var title = new TextBlock { Text = text, FontSize = 22, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Bottom };
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 4, 0, 12) };
                row.Children.Add(title);
                if (showAll == null) return row;
                var link = new TextBlock
                {
                    Text = "Show all", FontSize = 13, FontWeight = FontWeight.SemiBold, Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Bottom,
                    Cursor = new Cursor(StandardCursorType.Hand)
                };
                link.PointerEntered += (_, _) => link.TextDecorations = TextDecorations.Underline;
                link.PointerExited += (_, _) => link.TextDecorations = null;
                link.Tapped += (_, _) => showAll();
                Grid.SetColumn(link, 1);
                row.Children.Add(link);
                return row;
            }

            private Border Art(string url, double size, bool round, StreamGeometry icon, int version)
            {
                var image = new Image { Stretch = Stretch.UniformToFill, IsVisible = false };
                var placeholder = new PathIcon
                {
                    Data = icon, Width = size * 0.35, Height = size * 0.35, Foreground = Palette.TextMuted,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                };
                var art = new Border
                {
                    Width = size, Height = size, CornerRadius = new CornerRadius(round ? size / 2 : Math.Min(6, size / 10)), ClipToBounds = true,
                    Background = Palette.Input, Child = new Panel { Children = { placeholder, image } }
                };
                if (url.Length > 0) _ = LoadArtAsync(url, (int)Math.Ceiling(size * 2), image, placeholder, version);
                return art;
            }

            private async Task LoadArtAsync(string url, int width, Image image, PathIcon placeholder, int version)
            {
                var (bitmap, key) = await window._owner.RentLibraryThumbnailAsync(url, width, () => version == _version);
                if (bitmap == null) return;
                if (version != _version)
                {
                    window._owner.LibraryThumbnails.Release(key);
                    return;
                }
                _thumbnails.Add(key);
                image.Source = bitmap;
                image.IsVisible = true;
                placeholder.IsVisible = false;
            }

            private static Border PlayCircle(double size, Func<Task> play)
            {
                var circle = new Border
                {
                    Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = White, Cursor = new Cursor(StandardCursorType.Hand),
                    BoxShadow = BoxShadows.Parse("0 8 16 0 #60000000"),
                    Child = new PathIcon
                    {
                        Data = Icons.Play, Width = size * 0.42, Height = size * 0.42, Foreground = Black,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                    }
                };
                ToolTip.SetTip(circle, "Play");
                circle.PointerEntered += (_, _) => circle.Background = Palette.TextMuted;
                circle.PointerExited += (_, _) => circle.Background = White;
                circle.Tapped += async (_, e) =>
                {
                    e.Handled = true;
                    await play();
                };
                return circle;
            }

            private async Task TapAsync(MusicItem item)
            {
                if (item.Kind == "track") await PlayTrackAsync(item);
                else await OpenAsync(item);
            }

            private const double RecentTileHeight = 60;

            private Control RecentTiles(List<MusicItem> items)
            {
                var grid = new Avalonia.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(-4, 0, -4, 24) };
                foreach (var item in items) grid.Children.Add(RecentTile(item, _version));
                return grid;
            }

            private Border RecentTile(MusicItem item, int version)
            {
                var play = PlayCircle(34, () => PlayItemAsync(item));
                play.IsVisible = false;
                play.VerticalAlignment = VerticalAlignment.Center;
                play.Margin = new Thickness(0, 0, 12, 0);
                ToolTip.SetTip(play, $"Play {item.Name}");
                var art = Art(item.ImageUrl, RecentTileHeight, false, IconFor(item.Kind), version);
                art.CornerRadius = new CornerRadius(0);
                var name = new ContentText
                {
                    Text = item.Name, FontWeight = FontWeight.Bold, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(14, 0, 8, 0)
                };
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Children = { art, name, play } };
                Grid.SetColumn(name, 1);
                Grid.SetColumn(play, 2);
                var tile = new Border
                {
                    Height = RecentTileHeight, Margin = new Thickness(4), CornerRadius = new CornerRadius(4), ClipToBounds = true, Background = Palette.Card,
                    Cursor = new Cursor(StandardCursorType.Hand), Child = grid
                };
                ToolTip.SetTip(tile, item.Kind == "track" ? $"Play {item.Name}" : $"Open {item.Name}");
                tile.PointerEntered += (_, _) =>
                {
                    tile.Background = Palette.CardActive;
                    play.IsVisible = true;
                };
                tile.PointerExited += (_, _) =>
                {
                    tile.Background = Palette.Card;
                    play.IsVisible = false;
                };
                tile.Tapped += async (_, _) => await TapAsync(item);
                return tile;
            }

            private WrapPanel CardGrid(IEnumerable<MusicItem> items)
            {
                var grid = new WrapPanel { Margin = new Thickness(-12, 0, 0, 20) };
                foreach (var item in items) grid.Children.Add(ItemCard(item, _version));
                return grid;
            }

            private Border ItemCard(MusicItem item, int version)
            {
                bool round = item.Kind == "artist";
                var play = PlayCircle(44, () => PlayItemAsync(item));
                play.IsVisible = false;
                play.HorizontalAlignment = HorizontalAlignment.Right;
                play.VerticalAlignment = VerticalAlignment.Bottom;
                play.Margin = new Thickness(0, 0, 8, 8);
                ToolTip.SetTip(play, item.Kind switch
                {
                    "artist" => $"Play all music by {item.Name}", "genre" => $"Play all {item.Name} music", _ => $"Play {item.Name}"
                });
                var art = new Panel { Children = { Art(item.ImageUrl, CardArt, round, IconFor(item.Kind), version), play } };
                var words = new StackPanel
                {
                    Children =
                    {
                        art,
                        new ContentText
                        {
                            Text = item.Name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 10, 0, 2)
                        },
                        new ContentText
                        {
                            Text = item.Kind == "track" ? item.ArtistName : Loc.Detail(item.Subtitle), Classes = { "muted", "small" }, TextWrapping = TextWrapping.Wrap, MaxLines = 2,
                            TextTrimming = TextTrimming.CharacterEllipsis
                        }
                    }
                };
                var card = new Border
                {
                    Width = CardWidth, Padding = new Thickness(12), CornerRadius = new CornerRadius(8), Background = Brushes.Transparent,
                    Cursor = new Cursor(StandardCursorType.Hand), Child = words
                };
                card.PointerEntered += (_, _) =>
                {
                    card.Background = Palette.Card;
                    play.IsVisible = true;
                };
                card.PointerExited += (_, _) =>
                {
                    card.Background = Brushes.Transparent;
                    play.IsVisible = false;
                };
                card.Tapped += async (_, _) => await TapAsync(item);
                return card;
            }

            private static Grid SongHeader(bool showArt, bool showAlbum)
            {
                var columns = new List<string> { "36" };
                if (showArt) columns.Add(RowArt.ToString(CultureInfo.InvariantCulture));
                columns.Add("*");
                if (showAlbum) columns.Add("*");
                columns.Add("64");
                columns.Add("44");
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(',', columns)), Margin = new Thickness(8, 0, 8, 8) };
                void Add(string text, int column, HorizontalAlignment align = HorizontalAlignment.Left, int span = 1)
                {
                    var block = new TextBlock { Text = text, Classes = { "muted", "small" }, HorizontalAlignment = align };
                    Grid.SetColumn(block, column);
                    Grid.SetColumnSpan(block, span);
                    grid.Children.Add(block);
                }
                Add("#", 0, HorizontalAlignment.Center);
                Add("Title", 1, span: showArt ? 2 : 1);
                if (showAlbum) Add("Album", showArt ? 3 : 2);
                Add("Time", columns.Count - 2, HorizontalAlignment.Right);
                return new Grid { Children = { grid, new Border { Height = 1, Background = Palette.Input, VerticalAlignment = VerticalAlignment.Bottom } } };
            }

            private static string Duration(int ms)
            {
                var time = TimeSpan.FromMilliseconds(ms);
                return time.TotalHours >= 1
                    ? time.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
                    : $"{(int)time.TotalMinutes}:{time.Seconds:00}";
            }

            private Border TrackRow(MusicItem track, int? number, bool showArt, bool showAlbum, MusicItem? context, int index, bool inAlbum = false)
            {
                int version = _version;
                var columns = new List<string>();
                if (number != null) columns.Add("36");
                if (showArt) columns.Add("Auto");
                columns.Add("*");
                if (showAlbum) columns.Add("*");
                columns.Add("64");
                columns.Add("44");
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(',', columns)) };
                int column = 0;
                var playIcon = new PathIcon { Data = Icons.Play, Width = 16, Height = 16, IsVisible = false, HorizontalAlignment = HorizontalAlignment.Center };
                TextBlock? numberText = null;
                Border? shade = null;
                if (number is int n)
                {
                    numberText = new TextBlock { Text = n.ToString(CultureInfo.CurrentCulture), Classes = { "muted" }, HorizontalAlignment = HorizontalAlignment.Center };
                    grid.Children.Add(new Panel { VerticalAlignment = VerticalAlignment.Center, Children = { numberText, playIcon } });
                    column++;
                }
                if (showArt)
                {
                    var art = new Panel { Children = { Art(track.ImageUrl, RowArt, false, Icons.Music, version) } };
                    if (number == null)
                    {
                        playIcon.VerticalAlignment = VerticalAlignment.Center;
                        playIcon.IsVisible = true;
                        shade = new Border
                        {
                            Width = RowArt, Height = RowArt, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.Parse("#80000000")),
                            IsVisible = false, Child = playIcon
                        };
                        art.Children.Add(shade);
                    }
                    Grid.SetColumn(art, column++);
                    grid.Children.Add(art);
                }
                var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(showArt ? 12 : 0, 0, 12, 0) };
                title.Children.Add(new ContentText { Text = track.Name, TextTrimming = TextTrimming.CharacterEllipsis });
                title.Children.Add(new ContentText { Text = Loc.Detail(track.Subtitle), Classes = { "muted", "small" }, TextTrimming = TextTrimming.CharacterEllipsis });
                Grid.SetColumn(title, column++);
                grid.Children.Add(title);
                if (showAlbum)
                {
                    var album = new ContentText
                    {
                        Text = track.Album, Classes = { "muted", "small" }, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 12, 0)
                    };
                    Grid.SetColumn(album, column++);
                    grid.Children.Add(album);
                }
                var time = new TextBlock
                {
                    Text = track.DurationMs > 0 ? Duration(track.DurationMs) : string.Empty, Classes = { "muted", "small" },
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(time, column);
                grid.Children.Add(time);
                var more = MoreButton(track, inAlbum);
                Grid.SetColumn(more, column + 1);
                grid.Children.Add(more);

                var row = new Border
                {
                    Child = grid, Padding = new Thickness(8, 6), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent,
                    Cursor = new Cursor(StandardCursorType.Hand)
                };
                ToolTip.SetTip(row, $"Play {track.Name}");
                void Hover(bool on)
                {
                    row.Background = on ? Palette.Card : Brushes.Transparent;
                    if (numberText != null)
                    {
                        numberText.IsVisible = !on;
                        playIcon.IsVisible = on;
                    }
                    if (shade != null) shade.IsVisible = on;
                }
                row.PointerEntered += (_, _) => Hover(true);
                row.PointerExited += (_, _) => Hover(false);
                row.Tapped += async (_, _) =>
                {
                    if (context != null) await PlayContextAsync(context, tracks => Math.Max(0, tracks.FindIndex(t => t.Id == track.Id)), track.Name, false);
                    else await PlayTrackAsync(track);
                };
                return row;
            }

            private Control ActionRow(MediaServer server, MusicItem shown, MusicDetail detail)
            {
                var circle = PlayCircle(56, () => PlayItemAsync(shown));
                ToolTip.SetTip(circle, shown.Kind switch
                {
                    "artist" => $"Play all music by {shown.Name}", "genre" => $"Play all {shown.Name} music", _ => $"Play {shown.Name}"
                });
                circle.IsVisible = detail.Tracks.Count > 0 || shown.Kind is "artist" or "genre";
                var (shuffle, shuffleIcon) = IconButton(Icons.Shuffle);
                shuffleIcon.Width = shuffleIcon.Height = 28;
                shuffle.VerticalAlignment = VerticalAlignment.Center;
                shuffle.IsVisible = circle.IsVisible;
                ToolTip.SetTip(shuffle, shown.Kind == "artist" ? $"Shuffle all music by {shown.Name}" : $"Shuffle {shown.Name}");
                shuffle.Click += async (_, _) => await PlayItemAsync(shown, shuffle: true);
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 18, Margin = new Thickness(0, 0, 0, 20), Children = { circle, shuffle } };
                if (source.CanFavorite && shown.Kind is "album" or "artist" or "playlist")
                {
                    bool favorite = shown.Favorite;
                    var (heart, heartIcon) = IconButton(favorite ? Icons.Heart : Icons.HeartOutline);
                    heartIcon.Width = heartIcon.Height = 28;
                    heart.VerticalAlignment = VerticalAlignment.Center;
                    void Show()
                    {
                        heartIcon.Data = favorite ? Icons.Heart : Icons.HeartOutline;
                        heartIcon.Foreground = favorite ? Palette.Accent : Palette.Text;
                        ToolTip.SetTip(heart, favorite ? "Remove from your favourites" : "Add to your favourites");
                    }
                    Show();
                    heart.Click += async (_, _) =>
                    {
                        heart.IsEnabled = false;
                        if (await SetFavoriteAsync(shown, !favorite)) favorite = !favorite;
                        heart.IsEnabled = true;
                        Show();
                    };
                    row.Children.Add(heart);
                }
                if (source.MixOf(server, shown) != null)
                {
                    var mix = Pill("Instant Mix");
                    mix.VerticalAlignment = VerticalAlignment.Center;
                    ToolTip.SetTip(mix, $"Play a mix of music like {shown.Name}");
                    mix.Click += async (_, _) => await PlayMixAsync(shown);
                    row.Children.Add(mix);
                }
                if (shown.Kind == "album" && shown.ArtistId.Length > 0)
                {
                    var artist = Pill("Go to artist");
                    artist.VerticalAlignment = VerticalAlignment.Center;
                    artist.Click += async (_, _) => await OpenAsync(source.ArtistOf(server, shown.ArtistId, shown.ArtistName));
                    row.Children.Add(artist);
                }
                return row;
            }

            private Button MoreButton(MusicItem track, bool inAlbum)
            {
                var (more, icon) = IconButton(Icons.More);
                icon.Width = icon.Height = 18;
                icon.Foreground = Palette.TextMuted;
                more.VerticalAlignment = VerticalAlignment.Center;
                more.HorizontalAlignment = HorizontalAlignment.Right;
                ToolTip.SetTip(more, $"More options for {track.Name}");
                more.Tapped += (_, e) => e.Handled = true;
                bool favorite = track.Favorite;
                more.Click += (_, _) =>
                {
                    if (Server is not { } server) return;
                    var choices = new List<DropdownChoice>();
                    if (source.MixOf(server, track) != null) choices.Add(DropdownAction("Instant Mix", () => PlayMixAsync(track)));
                    if (source.CanFavorite)
                        choices.Add(DropdownAction(favorite ? "Remove from favourites" : "Add to favourites", async () =>
                        {
                            if (await SetFavoriteAsync(track, !favorite)) favorite = !favorite;
                        }));
                    if (track.ArtistId.Length > 0)
                        choices.Add(DropdownAction("Go to artist", () => OpenAsync(source.ArtistOf(server, track.ArtistId, track.ArtistName))));
                    if (!inAlbum && track.AlbumId.Length > 0)
                        choices.Add(DropdownAction("Go to album", () => OpenAsync(source.AlbumOf(server, track))));
                    if (choices.Count > 0) window.ShowDropdown(more, choices);
                };
                more.IsVisible = source.CanFavorite || track.ArtistId.Length > 0 || (!inAlbum && track.AlbumId.Length > 0);
                return more;
            }
        }
    }
}
