using Avalonia.Input.Platform;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class TidalPage
        {
            private static readonly IBrush White = new SolidColorBrush(Color.Parse("#FFFFFF"));
            private static readonly IBrush Black = new SolidColorBrush(Color.Parse("#000000"));
            private const double CardWidth = 176, CardArt = 152, TopArt = 92, HeaderArt = 192, RowArt = 40;

            private static Control Heading(string text, Action? showAll = null)
            {
                var title = new TextBlock { Text = text, FontSize = 22, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Bottom };
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 4, 0, 12) };
                row.Children.Add(title);
                if (showAll != null)
                {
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
                }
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
                var bitmap = await window._owner.LoadThumbnailAsync(url, width, () => version == _version);
                if (bitmap == null) return;
                if (version != _version)
                {
                    bitmap.Dispose();
                    return;
                }
                _bitmaps.Add(bitmap);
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

            private async Task TapAsync(TidalItem item)
            {
                if (item.Kind == NewPlaylist) await CreatePlaylistAsync(null, null);
                else if (item.Kind == "track") await PlayItemAsync(item);
                else await OpenAsync(item);
            }

            private Border TopCard(TidalItem item)
            {
                int version = _version;
                var play = PlayCircle(48, () => PlayItemAsync(item));
                play.IsVisible = false;
                play.HorizontalAlignment = HorizontalAlignment.Right;
                play.VerticalAlignment = VerticalAlignment.Bottom;
                string label = item.Kind is "track" or "album" ? $"{Loc.T(KindName(item.Kind))} • {item.Subtitle}" : Loc.T(KindName(item.Kind));
                var art = Art(item.ImageUrl, TopArt, item.Kind == "artist", IconFor(item.Kind), version);
                art.HorizontalAlignment = HorizontalAlignment.Left;
                var words = new StackPanel
                {
                    Children =
                    {
                        art,
                        new ContentText
                        {
                            Text = item.Name, FontSize = 28, FontWeight = FontWeight.Bold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 18, 0, 6)
                        },
                        new ContentText { Text = label, Classes = { "muted" }, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 60, 0) }
                    }
                };
                var card = new Border
                {
                    Background = Palette.Card, CornerRadius = new CornerRadius(8), Padding = new Thickness(20), Cursor = new Cursor(StandardCursorType.Hand),
                    Child = new Panel { Children = { words, play } }
                };
                card.PointerEntered += (_, _) =>
                {
                    card.Background = Palette.CardActive;
                    play.IsVisible = true;
                };
                card.PointerExited += (_, _) =>
                {
                    card.Background = Palette.Card;
                    play.IsVisible = false;
                };
                card.Tapped += async (_, _) => await TapAsync(item);
                return card;
            }

            private WrapPanel CardGrid(IEnumerable<TidalItem> items)
            {
                var grid = new WrapPanel { Margin = new Thickness(-12, 0, 0, 20) };
                foreach (var item in items) grid.Children.Add(ItemCard(item, _version));
                return grid;
            }

            private Border ItemCard(TidalItem item, int version)
            {
                bool round = item.Kind == "artist";
                var play = PlayCircle(44, () => PlayItemAsync(item));
                play.IsVisible = false;
                bool playable = item.Kind != NewPlaylist;
                play.HorizontalAlignment = HorizontalAlignment.Right;
                play.VerticalAlignment = VerticalAlignment.Bottom;
                play.Margin = new Thickness(0, 0, 8, 8);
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
                            Text = Loc.Detail(item.Subtitle), Classes = { "muted", "small" }, TextWrapping = TextWrapping.Wrap, MaxLines = 2,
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
                    play.IsVisible = playable;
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

            private Border TrackRow(TidalItem track, int? number, bool showArt, bool showAlbum, string listName, IReadOnlyList<TidalItem> list, int index,
                bool inAlbum = false, bool inMyTracks = false, TidalItem? ownPlaylist = null)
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
                    var art = new Panel { Children = { Art(track.ImageUrl, RowArt, false, IconFor(track.Kind), version) } };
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
                var by = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                if (track.Explicit)
                    by.Children.Add(new Border
                    {
                        Background = Palette.TextMuted, CornerRadius = new CornerRadius(2), Padding = new Thickness(4, 0), VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock { Text = "E", FontSize = 10, FontWeight = FontWeight.Bold, Foreground = Palette.Window }
                    });
                by.Children.Add(new ContentText { Text = Loc.Detail(track.Subtitle), Classes = { "muted", "small" }, TextTrimming = TextTrimming.CharacterEllipsis });
                title.Children.Add(by);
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
                var more = MoreButton(track, inAlbum, inMyTracks, ownPlaylist);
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
                row.Tapped += async (_, _) => await PlayAsync(listName, list.Count > 1 ? string.Empty : track.ImageUrl, list, index);
                return row;
            }

            private Control ActionRow(TidalItem shown, TidalDetail detail)
            {
                var play = PlayCircle(56, () => OnComputer ? OpenHereAsync(shown)
                    : detail.Tracks.Count == 0 ? Task.CompletedTask : PlayAsync(shown.Name, shown.ImageUrl, detail.Tracks, 0));
                play.IsVisible = detail.Tracks.Count > 0;
                var (more, moreIcon) = IconButton(Icons.More);
                moreIcon.Width = moreIcon.Height = 28;
                ToolTip.SetTip(more, $"More options for {shown.Name}");
                more.Click += (_, _) => ShowContextMenu(more, shown, detail);
                return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 18, Margin = new Thickness(0, 0, 0, 20), Children = { play, more } };
            }

            private Button MoreButton(TidalItem track, bool inAlbum, bool inMyTracks, TidalItem? ownPlaylist)
            {
                var (more, icon) = IconButton(Icons.More);
                icon.Width = icon.Height = 18;
                icon.Foreground = Palette.TextMuted;
                more.VerticalAlignment = VerticalAlignment.Center;
                more.HorizontalAlignment = HorizontalAlignment.Right;
                ToolTip.SetTip(more, $"More options for {track.Name}");
                more.Tapped += (_, e) => e.Handled = true;
                more.Click += (_, _) => ShowTrackMenu(more, track, inAlbum, inMyTracks, ownPlaylist);
                return more;
            }

            private DropdownChoice CollectionChoice(TidalItem item, bool collected) =>
                DropdownAction(collected ? "Remove from My Collection" : "Add to My Collection",
                    () => CommandAsync(() => window._owner.TidalCollectAsync(item, !collected),
                        collected ? $"Removed {item.Name} from My Collection" : $"Added {item.Name} to My Collection"));

            private void ShowTrackMenu(Control anchor, TidalItem track, bool inAlbum, bool inMyTracks, TidalItem? ownPlaylist)
            {
                bool collected = window._owner.TidalInCollection(track) ?? inMyTracks;
                var choices = new List<DropdownChoice>
                {
                    DropdownAction("Play next", () => QueueAsync([track], next: true, track.Name)),
                    DropdownAction("Add to queue", () => QueueAsync([track], next: false, track.Name)),
                    DropdownAction("Add to playlist…", () => ShowPlaylistPickerAsync(anchor, [track.Id], track.Name)),
                    CollectionChoice(track, collected)
                };
                if (ownPlaylist != null) choices.Insert(3, DropdownAction("Remove from this playlist", () => RemoveFromPlaylistAsync(ownPlaylist, track)));
                if (track.ArtistId.Length > 0)
                    choices.Add(DropdownAction("Go to artist", () => OpenAsync(new TidalItem("artist", track.ArtistId, track.ArtistName, "Artist", string.Empty))));
                if (!inAlbum && track.AlbumId.Length > 0)
                    choices.Add(DropdownAction("Go to album", () => OpenAsync(new TidalItem("album", track.AlbumId, track.Album, string.Empty, track.ImageUrl))));
                choices.Add(DropdownAction("Copy track link", () => CopyLinkAsync(track)));
                window.ShowDropdown(anchor, choices);
            }

            private void ShowContextMenu(Control anchor, TidalItem shown, TidalDetail detail)
            {
                var choices = new List<DropdownChoice>();
                if (detail.Tracks.Count > 0)
                {
                    choices.Add(DropdownAction("Play next", () => QueueAsync(detail.Tracks, next: true, shown.Name)));
                    choices.Add(DropdownAction("Add to queue", () => QueueAsync(detail.Tracks, next: false, shown.Name)));
                    if (shown.Kind != "artist")
                        choices.Add(DropdownAction("Add to playlist…", () => ShowPlaylistPickerAsync(anchor, detail.Tracks.Select(t => t.Id).ToList(), shown.Name)));
                }
                if (shown.Kind is "album" or "playlist" or "artist")
                    choices.Add(CollectionChoice(shown, window._owner.TidalInCollection(shown) == true));
                if (shown.Kind == "album" && shown.ArtistId.Length > 0)
                    choices.Add(DropdownAction("Go to artist", () => OpenAsync(new TidalItem("artist", shown.ArtistId, shown.ArtistName, "Artist", string.Empty))));
                if (shown.Kind != TidalMyTracks) choices.Add(DropdownAction("Copy link", () => CopyLinkAsync(shown)));
                if (shown.Kind is "album" or "playlist") choices.Add(DropdownAction("Save as preset…", () => SavePresetAsync(shown, detail)));
                if (detail.Mine && shown.Kind == "playlist") choices.Add(DropdownAction("Delete playlist…", () => DeletePlaylistAsync(shown)));
                if (choices.Count > 0) window.ShowDropdown(anchor, choices);
            }

            private async Task SavePresetAsync(TidalItem shown, TidalDetail detail)
            {
                if (await window.PickPresetSlotAsync(shown.Name, OnComputer ? null : AmpOf(_cboAmp), null) is not { } slot) return;
                string picture = shown.ImageUrl.Length > 0 ? shown.ImageUrl : detail.Tracks.FirstOrDefault(t => t.ImageUrl.Length > 0)?.ImageUrl ?? string.Empty;
                _status.Text = $"Saving {shown.Name} as preset {slot.Number}…";
                string? problem = await window._owner.SaveTidalPresetAsync(slot.Ip, slot.Number, shown, picture);
                await window.FinishPresetSaveAsync(slot, shown.Name, problem, _status);
            }

            private async Task CommandAsync(Func<Task<string?>> command, string done)
            {
                string? problem = await command();
                if (problem != null)
                {
                    await Dialogs.MessageAsync(window, problem, window._scale);
                    if (!window._owner.TidalLinked) ShowState();
                    return;
                }
                _status.Text = done;
            }

            private async Task QueueAsync(IReadOnlyList<TidalItem> tracks, bool next, string what)
            {
                if (OnComputer)
                {
                    await Dialogs.MessageAsync(window, "Play next and Add to queue only work on WiiM devices. In the TIDAL app, use its own menus for this.", window._scale);
                    return;
                }
                if (AmpOf(_cboAmp) is not { } ip) return;
                string target = window.TargetOf(ip);
                if (await window.RefuseLockedAsync(ip, target)) return;
                string name = window.DeviceName(target);
                bool? added = await window._owner.QueueTidalAsync(target, tracks, next);
                if (added == true)
                {
                    _status.Text = next ? $"{what} plays next on {name}" : $"Added {what} to the queue on {name}";
                    return;
                }
                await Dialogs.MessageAsync(window, added == null
                    ? $"Nothing from TIDAL is playing on {name} right now. Play something from TIDAL first, then add to its queue."
                    : "The device didn't accept the tracks. Check that it's switched on and reachable.", window._scale);
            }

            private async Task ShowPlaylistPickerAsync(Control anchor, IReadOnlyList<string> trackIds, string what)
            {
                _status.Text = "Loading your playlists…";
                var playlists = await window._owner.TidalMyPlaylistsAsync();
                _status.Text = string.Empty;
                if (playlists == null)
                {
                    await Dialogs.MessageAsync(window, window._owner.TidalFailure("TIDAL didn't answer. Check your internet connection and try again."), window._scale);
                    return;
                }
                var choices = new List<DropdownChoice>
                {
                    DropdownHeading("Add to playlist"),
                    DropdownAction("New playlist…", () => CreatePlaylistAsync(trackIds, what))
                };
                foreach (var playlist in playlists)
                    choices.Add(DropdownAction(playlist.Name, () => CommandAsync(() => window._owner.TidalAddToPlaylistAsync(playlist.Id, trackIds), $"Added {what} to {playlist.Name}")));
                if (anchor.IsAttachedToVisualTree()) window.ShowDropdown(anchor, choices);
            }

            private async Task CreatePlaylistAsync(IReadOnlyList<string>? trackIds, string? what)
            {
                string? name = (await Dialogs.PromptAsync(window, "Name of the new playlist:", what ?? string.Empty, window._scale))?.Trim();
                if (string.IsNullOrEmpty(name)) return;
                _status.Text = $"Making {name}…";
                var (playlist, problem) = await window._owner.TidalCreatePlaylistAsync(name);
                if (problem == null && playlist != null && trackIds is { Count: > 0 })
                    problem = await window._owner.TidalAddToPlaylistAsync(playlist.Id, trackIds);
                _status.Text = string.Empty;
                if (problem != null || playlist == null)
                {
                    await Dialogs.MessageAsync(window, problem ?? "TIDAL didn't make the playlist.", window._scale);
                    if (!window._owner.TidalLinked) ShowState();
                    return;
                }
                if (trackIds == null) await OpenAsync(playlist);
                _status.Text = trackIds is { Count: > 0 } ? $"Made {playlist.Name} and added {what}" : $"Made {playlist.Name}";
            }

            private async Task DeletePlaylistAsync(TidalItem playlist)
            {
                if (!await Dialogs.ConfirmAsync(window, $"Delete the playlist “{playlist.Name}” from your TIDAL account? This can't be undone.", window._scale)) return;
                string? problem = await window._owner.TidalDeletePlaylistAsync(playlist.Id);
                if (problem != null)
                {
                    await Dialogs.MessageAsync(window, problem, window._scale);
                    if (!window._owner.TidalLinked) ShowState();
                    return;
                }
                if (_history.Count > 0) await GoBackAsync();
                else await SearchAsync();
                _status.Text = $"Deleted {playlist.Name}";
            }

            private async Task RemoveFromPlaylistAsync(TidalItem playlist, TidalItem track)
            {
                string? problem = await window._owner.TidalRemoveFromPlaylistAsync(playlist.Id, [track]);
                if (problem != null)
                {
                    await Dialogs.MessageAsync(window, problem, window._scale);
                    if (!window._owner.TidalLinked) ShowState();
                    return;
                }
                if (_shown?.Id == playlist.Id)
                {
                    double offset = _scroll.Offset.Y;
                    await ShowDetailAsync(_shown);
                    _scroll.Offset = new Vector(0, offset);
                }
                _status.Text = $"Removed {track.Name} from {playlist.Name}";
            }

            private async Task CopyLinkAsync(TidalItem item)
            {
                if (TopLevel.GetTopLevel(window)?.Clipboard is not { } clipboard) return;
                await clipboard.SetTextAsync(TidalLink(item));
                _status.Text = "Link copied";
            }
        }
    }
}
