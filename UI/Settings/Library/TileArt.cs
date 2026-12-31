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
        private static readonly IBrush TileShade = new SolidColorBrush(Color.FromArgb(102, 0, 0, 0));

        private Button LayoutButton(Func<bool> showsTiles, Action<bool> change)
        {
            var (button, icon) = IconPill(Icons.ViewGrid, null);
            button.VerticalAlignment = VerticalAlignment.Center;
            void Apply()
            {
                bool tiles = showsTiles();
                icon.Data = tiles ? Icons.ViewRows : Icons.ViewGrid;
                ToolTip.SetTip(button, tiles ? "Show as a list" : "Show as big icons");
            }
            Apply();
            button.Click += (_, _) =>
            {
                change(!showsTiles());
                Apply();
            };
            return button;
        }

        private static (Border Cover, Image Art, PathIcon Icon) TileCoverOf(StreamGeometry geometry, Stretch stretch, bool plays)
        {
            var icon = new PathIcon
            {
                Data = geometry, Width = 64, Height = 64, Foreground = Palette.TextMuted,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            var art = new Image { Stretch = stretch, IsVisible = false };
            var picture = new SquarePanel { Children = { icon, art } };
            var cover = new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, Background = Palette.Input, Child = picture };
            if (!plays) return (cover, art, icon);
            var hint = new Panel
            {
                IsVisible = false, IsHitTestVisible = false,
                Children =
                {
                    new Border { Background = TileShade },
                    new Border
                    {
                        Width = 60, Height = 60, CornerRadius = new CornerRadius(30), Background = Palette.Accent,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                        Child = new PathIcon { Data = Icons.Play, Width = 32, Height = 32, Foreground = Palette.OnAccent }
                    }
                }
            };
            picture.Children.Add(hint);
            cover.PointerEntered += (_, _) => hint.IsVisible = true;
            cover.PointerExited += (_, _) => hint.IsVisible = false;
            return (cover, art, icon);
        }

        private static Border TileView(Control cover, Control text, Control? button)
        {
            var under = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 40, Margin = new Thickness(0, 6, 0, 0), Children = { text } };
            if (button != null)
            {
                button.VerticalAlignment = VerticalAlignment.Center;
                button.Margin = new Thickness(2, 0, -6, 0);
                Grid.SetColumn(button, 1);
                under.Children.Add(button);
            }
            var view = new Border
            {
                Child = new StackPanel { Children = { cover, under } }, Padding = new Thickness(8), Margin = new Thickness(0, 0, 2, 8),
                CornerRadius = new CornerRadius(12), Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand)
            };
            view.PointerEntered += (_, _) => view.Background = Palette.Card;
            view.PointerExited += (_, _) => view.Background = Brushes.Transparent;
            return view;
        }

        private sealed class TileArt(WiimController owner, ScrollViewer scroll)
        {
            private const int ArtWidth = 384;
            private const double LoadRoom = 600, KeepRoom = 1500;

            private sealed class Cover
            {
                public required string Url { get; init; }
                public Task<(Bitmap? Bitmap, string Key)> Loading { get; set; } = null!;
                public volatile int Users;
            }

            private sealed class Tile
            {
                public required Control View { get; init; }
                public required Image Art { get; init; }
                public required PathIcon Icon { get; init; }
                public required string Url { get; init; }
                public required string SmallUrl { get; init; }
                public Cover? Cover { get; set; }
            }

            private readonly List<Tile> _tiles = [];
            private readonly Dictionary<string, Cover> _covers = new();

            public int Held => _covers.Count;

            public void Add(Control view, Image art, PathIcon icon, string url, string smallUrl) =>
                _tiles.Add(new Tile { View = view, Art = art, Icon = icon, Url = url, SmallUrl = smallUrl });

            public void Queue()
            {
                if (_tiles.Count > 0) Dispatcher.UIThread.Post(Update, DispatcherPriority.Loaded);
            }

            public void Update()
            {
                double height = scroll.Viewport.Height, top = scroll.Offset.Y;
                if (height <= 0 || scroll.Content is not Visual content) return;
                Panel? host = null;
                double hostTop = 0;
                foreach (var tile in _tiles)
                {
                    if (tile.View.Bounds.Height <= 0 || tile.View.Parent is not TilePanel { Bounds.Height: > 0 } panel) continue;
                    if (panel != host)
                    {
                        if (panel.TranslatePoint(default, content) is not { } place) continue;
                        host = panel;
                        hostTop = place.Y;
                    }
                    double start = hostTop + tile.View.Bounds.Y, end = start + tile.View.Bounds.Height;
                    double room = tile.Cover == null ? LoadRoom : KeepRoom;
                    bool near = end > top - room && start < top + height + room;
                    if (near && tile.Cover == null) _ = ShowAsync(tile);
                    else if (!near && tile.Cover != null) Hide(tile);
                }
            }

            public void Clear()
            {
                foreach (var tile in _tiles) Hide(tile);
                _tiles.Clear();
            }

            private async Task ShowAsync(Tile tile)
            {
                if (!_covers.TryGetValue(tile.Url, out var cover))
                {
                    cover = new Cover { Url = tile.Url, Users = 1 };
                    _covers[tile.Url] = cover;
                    cover.Loading = LoadAsync(cover, tile.SmallUrl);
                }
                else cover.Users++;
                tile.Cover = cover;
                var (bitmap, _) = await cover.Loading;
                if (bitmap == null || tile.Cover != cover) return;
                tile.Art.Source = bitmap;
                tile.Art.IsVisible = true;
                tile.Icon.IsVisible = false;
            }

            private async Task<(Bitmap? Bitmap, string Key)> LoadAsync(Cover cover, string smallUrl)
            {
                var art = await owner.RentLibraryThumbnailAsync(cover.Url, ArtWidth, () => cover.Users > 0);
                return art.Bitmap == null && smallUrl != cover.Url && cover.Users > 0
                    ? await owner.RentLibraryThumbnailAsync(smallUrl, ArtWidth, () => cover.Users > 0)
                    : art;
            }

            private void Hide(Tile tile)
            {
                if (tile.Cover is not { } cover) return;
                tile.Cover = null;
                tile.Art.Source = null;
                tile.Art.IsVisible = false;
                tile.Icon.IsVisible = true;
                if (--cover.Users > 0) return;
                _covers.Remove(cover.Url);
                _ = ReleaseAsync(cover);
            }

            private async Task ReleaseAsync(Cover cover)
            {
                var (bitmap, key) = await cover.Loading;
                if (bitmap != null) owner.LibraryThumbnails.Release(key);
            }
        }
    }
}
