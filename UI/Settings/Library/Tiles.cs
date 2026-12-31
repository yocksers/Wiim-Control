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
        private sealed partial class LibraryPage
        {
            private TileArt? _tileArt;
            private TileArt LibraryTileArt => _tileArt ??= new TileArt(window._owner, _libraryScroll);
            private int _libraryLoadingVersion = -1;

            private Button BuildLibraryLayoutButton() => window.LayoutButton(() => window._owner.LibraryTiles, tiles =>
            {
                window._owner.LibraryTiles = tiles;
                RebuildLibraryRows();
            });

            private void RebuildLibraryRows()
            {
                if (_libraryRowsById.Count == 0 || _libraryLoadingVersion == _libraryFolderVersion) return;
                string? top = _libraryScroll.Offset.Y > 0
                    ? _libraryRowsById.FirstOrDefault(r => r.Value.TranslatePoint(new Point(0, r.Value.Bounds.Height / 2), _libraryRows) is { } p &&
                                                           p.Y >= _libraryScroll.Offset.Y).Key
                    : null;
                RemoveLibraryRows();
                ShowLibraryEntries(0);
                _libraryScroll.UpdateLayout();
                _libraryScroll.Offset = top != null && _libraryRowsById.TryGetValue(top, out var row) && row.TranslatePoint(default, _libraryRows) is { } place
                    ? new Vector(0, place.Y)
                    : default;
            }

            private TilePanel LibraryTileHost()
            {
                if (_libraryRows.Children.LastOrDefault() is TilePanel last) return last;
                var host = new TilePanel();
                _libraryRows.Children.Add(host);
                return host;
            }

            private Border LibraryTileOf(MediaEntry entry, int index)
            {
                bool album = IsLibraryAlbum(entry), plays = album || !entry.IsContainer;
                var (cover, art, icon) = TileCoverOf(LibraryIcon(entry), Stretch.UniformToFill, plays);
                ToolTip.SetTip(cover, plays ? $"Play {entry.Title}" : $"Open {entry.Title}");

                int depth = _libraryPath.Count;
                Task OpenAsync() => OpenLibraryFolderAsync(entry, depth);
                Task PlayAsync() => entry.IsContainer ? PlayLibraryContainerAsync(entry) : PlayLibraryFromAsync(index);
                cover.Tapped += async (_, _) => await (plays ? PlayAsync() : OpenAsync());

                var text = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent,
                    Children = { new ContentText { Text = entry.Title.Length > 0 ? entry.Title : Loc.T("(untitled)"), TextTrimming = TextTrimming.CharacterEllipsis } }
                };
                string detail = LibraryTileDetail(entry);
                if (detail.Length > 0)
                    text.Children.Add(new ContentText { Text = detail, Classes = { "muted", "small" }, TextTrimming = TextTrimming.CharacterEllipsis });
                ToolTip.SetTip(text, entry.IsContainer ? $"Open {entry.Title}" : $"Play {entry.Title}");
                text.Tapped += async (_, _) => await (entry.IsContainer ? OpenAsync() : PlayAsync());

                Control? more = null;
                if (!OpensInRoonOnly(entry)) more = LibraryMoreButton(entry, index, entry.IsContainer ? OpenAsync : null);
                var view = TileView(cover, text, more);
                if (entry.ArtUrl.Length > 0) LibraryTileArt.Add(view, art, icon, LibraryTileArtUrl(entry), entry.ArtUrl);
                return view;
            }

            private static string LibraryTileDetail(MediaEntry entry)
            {
                if (!entry.IsContainer)
                    return string.Join(" · ", new[] { entry.Duration > TimeSpan.Zero ? FormatTime((int)entry.Duration.TotalSeconds) : string.Empty, entry.Artist }
                        .Where(s => s.Length > 0));
                if (entry.Artist.Length > 0) return entry.Artist;
                return LibraryItemCount(entry);
            }

            private void ClearLibraryTiles() => LibraryTileArt.Clear();
        }
    }
}
