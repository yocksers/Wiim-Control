using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double PixelStageWidth = 1600;
        private const double PixelStageHeight = 900;
        private const double PixelCoverLeft = 120;
        private const double PixelCoverTop = 150;
        private const double PixelFrame = 12;
        private const double PixelShadow = 22;
        private const double PixelTextLeft = 840;
        private const double PixelTextWidth = 700;
        private const int PixelBlocks = 20;
        private const double PixelBlock = 26;
        private const double PixelBlockGap = 8;
        private const int PixelSampleSize = 24;
        private static readonly FontFamily PixelFont = new("avares://WiimControl/Assets/Fonts#Press Start 2P");
        private static readonly IBrush PixelBlockOff = new SolidColorBrush(Color.FromRgb(62, 62, 72));
        private static readonly IBrush PixelTitleBrush = new SolidColorBrush(Color.FromRgb(250, 250, 250));
        private static readonly IBrush PixelArtistBrush = new SolidColorBrush(Color.FromRgb(220, 220, 220));
        private static readonly IBrush PixelAlbumBrush = new SolidColorBrush(Color.FromRgb(165, 165, 165));

        private readonly Canvas _npPixel = new() { Width = PixelStageWidth, Height = PixelStageHeight, IsVisible = false };
        private readonly Canvas _npPixelBack = new() { Width = PixelStageWidth, Height = PixelStageHeight, IsVisible = false, IsHitTestVisible = false };
        private readonly Border _npPixelScanlines = new() { IsVisible = false, IsHitTestVisible = false };
        private readonly TextBlock _npPixelLabel = PixelText(22);
        private readonly TextBlock _npPixelTitle = PixelText(48, PixelTitleBrush, 2);
        private readonly TextBlock _npPixelArtist = PixelText(30, PixelArtistBrush);
        private readonly TextBlock _npPixelAlbum = PixelText(20, PixelAlbumBrush);
        private readonly TextBlock _npPixelElapsed = PixelText(18, PixelArtistBrush);
        private readonly TextBlock _npPixelTotal = PixelText(18, PixelArtistBrush);
        private readonly Rectangle[] _npPixelBlocks = new Rectangle[PixelBlocks];
        private List<Color> _npPixelPalette = [];
        private readonly StackPanel _npPixelProgress = new() { Spacing = 12, Margin = new Thickness(PixelVolumeIndent, 0, 0, 0) };
        private object? _npPixelArtSource;
        private const int PixelArtGrid = 64;
        private readonly Image _npPixelCover = new() { Stretch = Stretch.UniformToFill, IsVisible = false, IsHitTestVisible = false };
        private Bitmap? _npPixelCoverBitmap;
        private IBrush _npPixelAccent = Palette.Accent;

        private static TextBlock PixelText(double size, IBrush? brush = null, int lines = 1) => Loc.Keep(new TextBlock
        {
            FontFamily = PixelFont, FontSize = size, Foreground = brush ?? Palette.Accent, MaxWidth = PixelTextWidth,
            TextWrapping = lines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap, MaxLines = lines, TextTrimming = TextTrimming.CharacterEllipsis,
            LineHeight = size * 1.35
        });

        private void BuildPixel()
        {
            _owner.MakeTimeToggle(_npPixelElapsed, UpdatePixelProgress);
            RenderOptions.SetBitmapInterpolationMode(_npPixelCover, BitmapInterpolationMode.None);
            _npCover.PropertyChanged += (_, e) =>
            {
                if (e.Property == Image.SourceProperty)
                {
                    if (_npCover.Source is Bitmap art && !ReferenceEquals(art, _npPixelArtSource))
                    {
                        _npPixelArtSource = art;
                        ApplyPixelPalette(art);
                        MakePixelCover(art);
                    }
                }
                else if (e.Property == IsVisibleProperty) ApplyPixelCover();
            };
            double frameSize = StageCover + PixelFrame * 4;
            _npPixelBack.Children.Add(Place(new Rectangle
            {
                Width = frameSize, Height = frameSize, Fill = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0))
            }, PixelCoverLeft - PixelFrame * 2 + PixelShadow, PixelCoverTop - PixelFrame * 2 + PixelShadow));
            _npPixelBack.Children.Add(Place(new Rectangle
            {
                Width = frameSize, Height = frameSize, Fill = new SolidColorBrush(Color.FromRgb(130, 130, 130))
            }, PixelCoverLeft - PixelFrame * 2, PixelCoverTop - PixelFrame * 2));
            _npPixelBack.Children.Add(Place(new Rectangle
            {
                Width = StageCover + PixelFrame * 2, Height = StageCover + PixelFrame * 2, Fill = new SolidColorBrush(Color.FromRgb(240, 240, 240))
            }, PixelCoverLeft - PixelFrame, PixelCoverTop - PixelFrame));

            var blocks = PixelBlockRow(_npPixelBlocks, SeekPixel);
            ToolTip.SetTip(blocks, "Click or drag to jump in the song");
            var times = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), Width = PixelBlocks * (PixelBlock + PixelBlockGap) - PixelBlockGap };
            _npPixelTotal.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(_npPixelTotal, 1);
            times.Children.Add(_npPixelElapsed);
            times.Children.Add(_npPixelTotal);
            _npPixelProgress.Children.Add(blocks);
            _npPixelProgress.Children.Add(times);
            var text = new StackPanel
            {
                Width = PixelTextWidth, Spacing = 26,
                Children = { _npPixelLabel, _npPixelTitle, _npPixelArtist, _npPixelAlbum, new Border { Height = 10 }, BuildPixelButtons(), _npPixelProgress, BuildPixelVolume() }
            };
            _npPixel.Children.Add(Place(text, PixelTextLeft, PixelCoverTop - 10));
            _npPixelLabel.Text = Loc.T("Now playing").ToUpper(CultureInfo.CurrentCulture);
            int cover = _npStage.Children.IndexOf(_npCoverCard);
            _npStage.Children.Insert(cover, _npPixelBack);
            _npStage.Children.Add(_npPixel);
            _npPixelScanlines.Background = ScanlineBrush();
            Grid.SetRowSpan(_npPixelScanlines, 2);
        }

        private static ImageBrush ScanlineBrush()
        {
            var lines = new WriteableBitmap(new PixelSize(1, 4), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (var buffer = lines.Lock())
            {
                var pixels = new byte[4 * 4];
                pixels[3 * 4 + 3] = 46;
                System.Runtime.InteropServices.Marshal.Copy(pixels, 0, buffer.Address, pixels.Length);
            }
            return new ImageBrush(lines)
            {
                TileMode = TileMode.Tile, Stretch = Stretch.None, DestinationRect = new RelativeRect(0, 0, 1, 4, RelativeUnit.Absolute)
            };
        }

        private void ApplyPixelStyle(NowPlayingStyle style)
        {
            bool on = style == NowPlayingStyle.Pixel;
            _npPixel.IsVisible = _npPixelBack.IsVisible = _npPixelScanlines.IsVisible = on;
            if (style != NowPlayingStyle.Polaroid) _npCoverShadow.IsVisible = !on;
            ApplyPixelText();
            ApplyPixelCover();
            if (!on) return;
            _npCoverCard.Width = _npCoverCard.Height = StageCover;
            Canvas.SetLeft(_npCoverCard, PixelCoverLeft);
            Canvas.SetTop(_npCoverCard, PixelCoverTop);
            UpdatePixelProgress();
        }

        private void MakePixelCover(Bitmap? art)
        {
            Bitmap? pixels = null;
            if (art != null)
                try
                {
                    double ratio = art.PixelSize.Height / (double)Math.Max(1, art.PixelSize.Width);
                    pixels = art.CreateScaledBitmap(new PixelSize(PixelArtGrid, Math.Max(1, (int)Math.Round(PixelArtGrid * ratio))), BitmapInterpolationMode.MediumQuality);
                }
                catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException) { }
            var old = _npPixelCoverBitmap;
            _npPixelCoverBitmap = pixels;
            _npPixelCover.Source = pixels;
            old?.Dispose();
            ApplyPixelCover();
        }

        private void ApplyPixelCover() =>
            _npPixelCover.IsVisible = NpStyle == NowPlayingStyle.Pixel && _owner.PixelArtwork && _npPixelCoverBitmap != null && _npCover.IsVisible;

        private Task SetPixelArtwork(bool on)
        {
            _owner.PixelArtwork = on;
            ApplyPixelCover();
            return Task.CompletedTask;
        }

        private void ApplyPixelText() =>
            _npPixelLabel.IsVisible = _npPixelTitle.IsVisible = _npPixelArtist.IsVisible = _npPixelAlbum.IsVisible = _owner.NowPlayingTextShown;

        private void UpdatePixelTrack(DeviceStatus status)
        {
            var culture = CultureInfo.CurrentCulture;
            _npPixelTitle.Text = status.Title.ToUpper(culture);
            _npPixelArtist.Text = status.Artist.ToUpper(culture);
            _npPixelAlbum.Text = status.Album.ToUpper(culture);
            _npPixelAlbum.IsVisible = _owner.NowPlayingTextShown && status.Album.Trim().Length > 0;
            if (_npCover.Source is Bitmap art && !ReferenceEquals(art, _npPixelArtSource))
            {
                _npPixelArtSource = art;
                ApplyPixelPalette(art);
                MakePixelCover(art);
            }
            else if (_npCover.Source == null && _npPixelArtSource != null)
            {
                _npPixelArtSource = null;
                MakePixelCover(null);
            }
            UpdatePixelProgress();
            UpdatePixelButtons(status);
            UpdatePixelVolume();
        }

        private void UpdatePixelProgress()
        {
            if (!_npPixel.IsVisible || _npControls is not { } c || _npPixelSeeking) return;
            double maximum = c.Position.Maximum, value = c.Position.Value;
            _npPixelProgress.IsVisible = NpControlsShown && c.PositionRow.IsVisible && maximum > 0;
            int lit = maximum > 0 ? (int)Math.Round(PixelBlocks * Math.Clamp(value / maximum, 0, 1)) : 0;
            for (int i = 0; i < PixelBlocks; i++)
            {
                var fill = i < lit ? _npPixelAccent : PixelBlockOff;
                if (!ReferenceEquals(_npPixelBlocks[i].Fill, fill)) _npPixelBlocks[i].Fill = fill;
            }
            _npPixelElapsed.Text = _owner.ElapsedText(value, maximum);
            _npPixelTotal.Text = FormatTime((int)maximum);
        }

        private void ApplyPixelPalette(Bitmap art)
        {
            List<Color> colors;
            try { colors = CoverPalette(art); }
            catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException) { return; }
            if (colors.Count == 0) return;
            var accent = colors.OrderByDescending(c => Saturation(c) * 2 + Brightness(c) * (Brightness(c) > 0.25 ? 1 : 0)).First();
            _npPixelAccent = new SolidColorBrush(accent);
            _npPixelLabel.Foreground = _npPixelAccent;
            _npPixelPalette = colors.OrderBy(Brightness).ToList();
            foreach (var block in _npPixelBlocks) block.Fill = PixelBlockOff;
            UpdatePixelProgress();
            UpdatePixelVolume(force: true);
        }

        private static double Brightness(Color c) => (c.R * 0.299 + c.G * 0.587 + c.B * 0.114) / 255;

        private static double Saturation(Color c)
        {
            double max = Math.Max(c.R, Math.Max(c.G, c.B)) / 255.0, min = Math.Min(c.R, Math.Min(c.G, c.B)) / 255.0;
            return max <= 0 ? 0 : (max - min) / max;
        }

        private static List<Color> CoverPalette(Bitmap art)
        {
            using var sample = art.CreateScaledBitmap(new PixelSize(PixelSampleSize, PixelSampleSize), BitmapInterpolationMode.MediumQuality);
            var pixels = new byte[PixelSampleSize * PixelSampleSize * 4];
            var handle = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                sample.CopyPixels(new PixelRect(0, 0, PixelSampleSize, PixelSampleSize), handle.AddrOfPinnedObject(), pixels.Length, PixelSampleSize * 4);
            }
            finally
            {
                handle.Free();
            }
            bool rgba = sample.Format == PixelFormat.Rgba8888;
            var buckets = new Dictionary<int, (int Count, long R, long G, long B)>();
            for (int i = 0; i < pixels.Length; i += 4)
            {
                byte r = rgba ? pixels[i] : pixels[i + 2], g = pixels[i + 1], b = rgba ? pixels[i + 2] : pixels[i];
                int key = (r >> 5) << 6 | (g >> 5) << 3 | (b >> 5);
                buckets.TryGetValue(key, out var bucket);
                buckets[key] = (bucket.Count + 1, bucket.R + r, bucket.G + g, bucket.B + b);
            }
            var colors = new List<Color>();
            foreach (var bucket in buckets.Values.OrderByDescending(b => b.Count))
            {
                var color = Color.FromRgb((byte)(bucket.R / bucket.Count), (byte)(bucket.G / bucket.Count), (byte)(bucket.B / bucket.Count));
                if (colors.Any(c => Math.Abs(c.R - color.R) + Math.Abs(c.G - color.G) + Math.Abs(c.B - color.B) < 60)) continue;
                colors.Add(color);
                if (colors.Count == 16) break;
            }
            return colors;
        }
    }
}
