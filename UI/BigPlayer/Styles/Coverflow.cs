using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double FlowCentre = DesignWidth / 2;
        private const double FlowMiddle = 330;
        private const double FlowSize = 420;
        private const double FlowSideSize = 290;
        private const double FlowFarSize = 210;
        private const double FlowEdgeSize = 160;
        private const double FlowStep = 330;
        private const double FlowFarStep = 280;
        private const double FlowEdgeStep = 170;
        private const double FlowAngle = 42;
        private const double FlowDepth = 900;
        private const int FlowSide = 2;
        private const double FlowSlideSeconds = 0.65;
        private const double FlowMaxShift = 1.8;
        private const double FlowFlipSoonest = 12;
        private const double FlowFlipLatest = 35;
        private const int FlowArtWidth = 640;
        private static readonly TimeSpan FlowArtWait = TimeSpan.FromSeconds(1.4);
        private static readonly TimeSpan FlowQueueLag = TimeSpan.FromSeconds(6);

        private sealed record FlowCard(Canvas Root, Border Shadow, Border Box, Border Mirror, Control Floor, Image Picture, Image MirrorPicture, PathIcon Icon, ScaleTransform Scale, Rotate3DTransform Turn, TranslateTransform Move);

        private sealed record FlowChange(PlayedSong Song, int Step, PlayedSong? Known, bool KeepArt);

        private readonly Grid _npCoverflow = new() { IsVisible = false };
        private readonly Canvas _npFlowStage = new() { Width = DesignWidth, Height = 640, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 20, 0, 0) };
        private readonly Border _npCoverflowControls = new() { Width = 640, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 34) };
        private readonly Dictionary<int, FlowCard> _npFlowCards = [];
        private readonly Dictionary<string, Task<Bitmap?>> _npFlowArt = [];
        private readonly Dictionary<string, Bitmap> _npFlowKept = [];
        private readonly DispatcherTimer _npFlowTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
        private readonly DispatcherTimer _npFlowWait = new() { Interval = FlowArtWait };
        private string _npFlowIp = string.Empty;
        private PlayedSong? _npFlowSong;
        private DateTime _npFlowSongAt;
        private PlayedSong? _npFlowNow;
        private List<PlayedSong> _npFlowBefore = [];
        private List<PlayedSong> _npFlowAfter = [];
        private List<PlayedSong> _npFlowNextAfter = [];
        private List<PlayedSong> _npFlowQueueBefore = [];
        private Bitmap? _npFlowSharp;
        private FlowChange? _npFlowChange;
        private double _npFlowShift;
        private double _npFlowShiftFrom;
        private DateTime _npFlowShiftStart;
        private bool _npFlowAppears;
        private readonly DispatcherTimer _npFlowFlipWait = new();
        private readonly DispatcherTimer _npFlowFlipTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
        private int? _npFlowFlipKey;
        private double _npFlowFlipTurn;
        private DateTime _npFlowFlipStart;
        private double _npFlowProgress = 1;

        private static bool IsCoverflow(NowPlayingStyle style) => style == NowPlayingStyle.Coverflow;

        private void BuildCoverflow()
        {
            for (int offset = -FlowSide - 1; offset <= FlowSide + 1; offset++)
            {
                var card = BuildFlowCard();
                _npFlowCards[offset] = card;
                Canvas.SetLeft(card.Root, FlowCentre - FlowSize / 2);
                Canvas.SetTop(card.Root, FlowMiddle - FlowSize / 2);
                _npFlowStage.Children.Add(card.Root);
            }
            _npCoverflow.Children.Add(new Viewbox
            {
                Stretch = Stretch.Uniform,
                Child = new Panel { Width = DesignWidth, Height = DesignHeight, Children = { _npFlowStage, _npCoverflowControls } }
            });
            _npFlowTimer.Tick += (_, _) => StepCoverflowSlide();
            _npFlowWait.Tick += (_, _) => FinishFlowChange(animate: true);
            _npFlowFlipWait.Tick += (_, _) => StartFlowFlip();
            _npFlowFlipTimer.Tick += (_, _) => StepFlowFlip();
            _npFlowFloatTimer.Tick += (_, _) => StartFlowFloat();
            ShowFlowCovers();
        }

        private static FlowCard BuildFlowCard()
        {
            var corners = new CornerRadius(14);
            var picture = new Image { Width = FlowSize, Height = FlowSize, Stretch = Stretch.UniformToFill };
            var mirrorPicture = new Image
            {
                Width = FlowSize, Height = FlowSize, Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top,
                RenderTransformOrigin = RelativePoint.Center, RenderTransform = new ScaleTransform(1, -1)
            };
            RenderOptions.SetBitmapInterpolationMode(picture, BitmapInterpolationMode.HighQuality);
            var icon = new PathIcon
            {
                Data = Icons.Music, Width = 130, Height = 130, Foreground = Palette.TextDim,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            var shadow = new Border { Width = FlowSize, Height = FlowSize, CornerRadius = corners, BoxShadow = BoxShadows.Parse("0 26 70 0 #B0000000"), CacheMode = new BitmapCache() };
            var box = new Border
            {
                Width = FlowSize, Height = FlowSize, CornerRadius = corners, ClipToBounds = true, Background = Palette.Input,
                Child = new Panel { Children = { icon, picture } }
            };
            var mirror = new Border
            {
                Width = FlowSize, Height = FlowMirrorHeight, CornerRadius = new CornerRadius(corners.BottomLeft, corners.BottomRight, 0, 0), ClipToBounds = true, OpacityMask = MirrorFade(),
                Child = new Panel { Height = FlowSize, VerticalAlignment = VerticalAlignment.Top, Children = { mirrorPicture } }
            };
            var mirrorLayer = FlowMirrorLayer(mirror);
            var floor = FlowFloor();
            var scale = new ScaleTransform();
            var turn = new Rotate3DTransform { Depth = FlowDepth };
            var move = new TranslateTransform();
            var root = new Canvas
            {
                Width = FlowSize, Height = FlowSize, IsVisible = false, RenderTransformOrigin = RelativePoint.Center,
                RenderTransform = new TransformGroup { Children = { scale, turn, move } }, Children = { shadow, mirrorLayer, floor, box }
            };
            return new FlowCard(root, shadow, box, mirrorLayer, floor, picture, mirrorPicture, icon, scale, turn, move);
        }

        private static LinearGradientBrush MirrorFade() => new()
        {
            StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.FromArgb(80, 0, 0, 0), 0), new GradientStop(Color.FromArgb(0, 0, 0, 0), 1) }
        };

        private static (double X, double Size, double Angle, double Opacity) FlowPlace(double offset)
        {
            double away = Math.Abs(offset), near = Math.Min(away, 1), far = Math.Clamp(away - 1, 0, 1), edge = Math.Clamp(away - 2, 0, 1);
            double size = FlowSize - (FlowSize - FlowSideSize) * near - (FlowSideSize - FlowFarSize) * far - (FlowFarSize - FlowEdgeSize) * edge;
            double x = Math.Sign(offset) * (FlowStep * near + FlowFarStep * far + FlowEdgeStep * edge);
            return (x, size, Math.Sign(offset) * -FlowAngle * near, (1 - 0.25 * near - 0.2 * far) * (1 - edge));
        }

        private PlayedSong? FlowSongAt(int offset) => offset switch
        {
            0 => _npFlowNow,
            < 0 => _npFlowBefore.Count + offset >= 0 ? _npFlowBefore[_npFlowBefore.Count + offset] : null,
            _ => offset <= _npFlowAfter.Count ? _npFlowAfter[offset - 1] : null
        };

        private void ArrangeCoverflow()
        {
            foreach (var (key, card) in _npFlowCards)
            {
                double offset = key + _npFlowShift;
                var (x, size, angle, opacity) = FlowPlace(offset);
                if (key == 0 && _npFlowAppears) opacity *= Math.Clamp(_npFlowProgress * 3, 0, 1);
                bool shown = opacity > 0.001 && (key == 0 || FlowSongAt(key) != null);
                card.Root.IsVisible = shown;
                if (!shown) continue;
                card.Scale.ScaleX = card.Scale.ScaleY = size / FlowSize;
                card.Turn.AngleY = key == _npFlowFlipKey ? CoverflowOrder.FlipAngle(angle, _npFlowFlipTurn) : angle;
                card.Move.X = x;
                card.Root.Opacity = opacity;
                card.Shadow.Opacity = Math.Max(0, 1 - Math.Abs(offset));
                card.Root.ZIndex = 100 - (int)Math.Round(Math.Abs(offset) * 20);
            }
        }

        private void UpdateCoverflowTrack(string ip, DeviceStatus status)
        {
            if (status.Title.Trim().Length == 0) return;
            var song = new PlayedSong(status.Title, status.Artist, status.Album, status.ArtUrl);
            var now = DateTime.UtcNow;
            _owner.PlayHistory.Note(ip, song, now);
            _owner.PlayHistory.SetArt(ip, song.ArtUrl);
            var old = _npFlowSong;
            bool sameArt = song.ArtUrl.Length > 0 && _npControls is { } c && c.Art.ImageUrl == song.ArtUrl && c.Art.Bitmap != null;
            if (old == null || ip != _npFlowIp)
            {
                StopFlowChange();
                _npFlowIp = ip;
                _npFlowSong = _npFlowNow = song;
                _npFlowSongAt = now;
                _npFlowAfter = [];
                _npFlowQueueBefore = [];
                _npFlowSharp = sameArt ? _npCover.Source as Bitmap : null;
                _npFlowBefore = CoverflowOrder.Before(_owner.PlayHistory.Before(ip), [], song);
                ShowFlowCovers();
                return;
            }
            _npFlowSong = song;
            if (old.Same(song)) return;
            if (now - _npFlowSongAt < PlayHistory.LateArtist && old.Title.Trim().Equals(song.Title.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                if (_npFlowChange is { } waiting) _npFlowChange = waiting with { Song = song };
                else _npFlowNow = song;
                return;
            }
            FinishFlowChange(animate: false);
            _npFlowSongAt = now;
            KeepFlowCover(old);
            int step = CoverflowOrder.Step(_npFlowBefore, _owner.PlayHistory.Before(ip), old, song);
            if (step < 0) _owner.PlayHistory.Forget(ip, old);
            (var known, _npFlowNextAfter) = CoverflowOrder.Move(_npFlowBefore, _npFlowAfter, old, song, step);
            bool sameAlbum = song.Album.Trim().Length > 0 && song.Album.Trim().Equals(old.Album.Trim(), StringComparison.OrdinalIgnoreCase);
            _npFlowChange = new FlowChange(song, step, known, sameArt);
            bool ready = step == 0 || (sameArt && sameAlbum) || (known != null && FlowCover(known) != null);
            if (!IsCoverflow(NpStyle) || !NpShowing) FinishFlowChange(animate: false);
            else if (ready) FinishFlowChange(animate: true);
            else _npFlowWait.Start();
        }

        private void FinishFlowChange(bool animate, Bitmap? arrived = null)
        {
            _npFlowWait.Stop();
            if (_npFlowChange is not { } change) return;
            _npFlowChange = null;
            _npFlowAppears = change.Known == null;
            MoveFlowLanes(change.Step);
            _npFlowNow = change.Known is { } known ? known with { ArtUrl = known.ArtUrl.Length > 0 ? known.ArtUrl : change.Song.ArtUrl } : change.Song;
            _npFlowAfter = _npFlowNextAfter;
            _npFlowSharp = arrived ?? (change.KeepArt ? _npFlowSharp : null);
            _npFlowBefore = CoverflowOrder.Before(_owner.PlayHistory.Before(_npFlowIp), _npFlowQueueBefore, _npFlowNow);
            if (_npFlowFlipKey is { } flipping) _npFlowFlipKey = flipping == change.Step ? null : flipping - change.Step;
            if (animate && change.Step != 0)
            {
                _npFlowShiftFrom = _npFlowShift = Math.Clamp(_npFlowShift + change.Step, -FlowMaxShift, FlowMaxShift);
                _npFlowShiftStart = DateTime.UtcNow;
                _npFlowProgress = 0;
                _npFlowTimer.Start();
            }
            else EndCoverflowSlide();
            ShowFlowCovers();
            if (animate) ReleaseNowPlayingText();
        }

        private void StopFlowChange()
        {
            _npFlowWait.Stop();
            _npFlowChange = null;
            EndCoverflowSlide();
        }

        private void EndCoverflowSlide()
        {
            _npFlowTimer.Stop();
            _npFlowShift = 0;
            _npFlowProgress = 1;
        }

        private void StepCoverflowSlide()
        {
            _npFlowProgress = Math.Clamp((DateTime.UtcNow - _npFlowShiftStart).TotalSeconds / FlowSlideSeconds, 0, 1);
            _npFlowShift = _npFlowShiftFrom * Math.Pow(1 - _npFlowProgress, 3);
            if (_npFlowProgress >= 1) EndCoverflowSlide();
            ArrangeCoverflow();
        }

        private void UpdateFlowFlips(bool on)
        {
            if (on == _npFlowFlipWait.IsEnabled) return;
            if (on) PlanFlowFlip();
            else
            {
                _npFlowFlipWait.Stop();
                EndFlowFlip();
            }
        }

        private void PlanFlowFlip()
        {
            _npFlowFlipWait.Stop();
            _npFlowFlipWait.Interval = TimeSpan.FromSeconds(FlowFlipSoonest + Random.Shared.NextDouble() * (FlowFlipLatest - FlowFlipSoonest));
            _npFlowFlipWait.Start();
        }

        private void StartFlowFlip()
        {
            PlanFlowFlip();
            if (_npFlowTimer.IsEnabled || _npFlowFlipTimer.IsEnabled || _npFlowChange != null) return;
            var covers = _npFlowCards.Where(c => c.Key != 0 && Math.Abs(c.Key) <= FlowSide && c.Value.Root.IsVisible && c.Value.Picture.Source != null).Select(c => c.Key).ToList();
            if (covers.Count == 0) return;
            _npFlowFlipKey = covers[Random.Shared.Next(covers.Count)];
            _npFlowFlipTurn = 0;
            _npFlowFlipStart = DateTime.UtcNow;
            _npFlowFlipTimer.Start();
        }

        private void StepFlowFlip()
        {
            double progress = (DateTime.UtcNow - _npFlowFlipStart).TotalSeconds / ArtFlipSeconds;
            if (progress >= 1)
            {
                EndFlowFlip();
                return;
            }
            _npFlowFlipTurn = Ease(progress);
            ArrangeCoverflow();
        }

        private void EndFlowFlip()
        {
            _npFlowFlipTimer.Stop();
            if (_npFlowFlipKey == null) return;
            _npFlowFlipKey = null;
            ArrangeCoverflow();
        }

        private void CoverflowArtPlaced(Bitmap? bitmap)
        {
            if (_npFlowChange != null)
            {
                if (bitmap != null) FinishFlowChange(animate: true, bitmap);
                return;
            }
            _npFlowSharp = bitmap;
            ShowFlowCover(0);
        }

        private void ShowCoverflowQueue(List<QueueEntry> entries, int current)
        {
            var songs = entries.Select(e => new PlayedSong(e.Title, e.Artist, e.Album, e.ArtUrl)).ToList();
            bool known = current >= 0 && current < songs.Count;
            if (known && _npFlowSong is { } song && !SameTitle(songs[current].Title, song.Title) && DateTime.UtcNow - _npFlowSongAt < FlowQueueLag) return;
            _npFlowQueueBefore = known ? songs[..current] : [];
            var after = known ? songs.Skip(current + 1).Take(CoverflowOrder.Shown).Select(KnownFlowSong).ToList() : [];
            if (_npFlowChange is { } change)
            {
                _npFlowNextAfter = after;
                if (known && change.Known == null) _npFlowChange = change with { Known = songs[current] };
                if (_npFlowChange.Known is { } next) _ = LoadFlowArtAsync(next.ArtUrl);
                return;
            }
            _npFlowAfter = after;
            if (known && _npFlowNow is { ArtUrl.Length: 0 } now) _npFlowNow = now with { ArtUrl = songs[current].ArtUrl };
            _npFlowBefore = CoverflowOrder.Before(_owner.PlayHistory.Before(_npFlowIp), _npFlowQueueBefore, _npFlowNow);
            ShowFlowCovers();
        }

        private PlayedSong KnownFlowSong(PlayedSong song) =>
            _npFlowAfter.Find(s => CoverflowOrder.SameTitle(s.Title, song.Title) && _npFlowKept.ContainsKey(s.Key)) ?? song;

        private void ClearCoverflow()
        {
            StopFlowChange();
            _npFlowIp = string.Empty;
            _npFlowSong = _npFlowNow = null;
            _npFlowBefore = [];
            _npFlowAfter = [];
            _npFlowQueueBefore = [];
            _npFlowSharp = null;
            ShowFlowCovers();
        }

        private bool IsFlowShowing(Bitmap bitmap) =>
            ReferenceEquals(_npFlowSharp, bitmap) || _npFlowCards.Values.Any(card => ReferenceEquals(card.Picture.Source, bitmap));

        private void KeepFlowCover(PlayedSong song)
        {
            if (!IsCoverflow(NpStyle) || _npFlowSharp is not { } sharp) return;
            var size = sharp.PixelSize;
            if (size.Width <= 0 || size.Height <= 0) return;
            double scale = Math.Min(1, (double)FlowArtWidth / Math.Min(size.Width, size.Height));
            var kept = sharp.CreateScaledBitmap(new PixelSize(Math.Max(1, (int)(size.Width * scale)), Math.Max(1, (int)(size.Height * scale))), BitmapInterpolationMode.HighQuality);
            if (_npFlowKept.Remove(song.Key, out var before)) _owner.DisposeWhenUnused([before]);
            _npFlowKept[song.Key] = kept;
        }

        private Bitmap? FlowCover(PlayedSong song)
        {
            if (_npFlowKept.TryGetValue(song.Key, out var kept)) return kept;
            return _npFlowArt.TryGetValue(song.ArtUrl, out var download) && download.IsCompletedSuccessfully ? download.Result : null;
        }

        private void ShowFlowCovers()
        {
            if (IsCoverflow(NpStyle))
            {
                foreach (int offset in _npFlowCards.Keys)
                    if (FlowSongAt(offset) is { } song && FlowCover(song) == null && !IsOnDevice(song.ArtUrl, _npFlowIp)) _ = LoadFlowArtAsync(song.ArtUrl);
            }
            foreach (int offset in _npFlowCards.Keys) ShowFlowCover(offset);
            DropFlowCovers();
            ArrangeCoverflow();
        }

        private void ShowFlowCover(int offset)
        {
            var card = _npFlowCards[offset];
            var cover = FlowSongAt(offset) is { } song ? FlowCover(song) : null;
            if (offset == 0 && _npFlowSharp != null) cover = _npFlowSharp;
            card.Picture.Source = card.MirrorPicture.Source = cover;
            card.Icon.IsVisible = cover == null;
            if (offset == 0) card.Icon.Data = _npCoverPlaceholder.Data ?? Icons.Music;
        }

        private void DropFlowCovers()
        {
            var songs = _npFlowCards.Keys.Select(FlowSongAt).OfType<PlayedSong>().Concat(_npFlowNextAfter).ToList();
            var urls = songs.Select(s => s.ArtUrl).ToHashSet();
            var keys = _owner.PlayHistory.Keys();
            keys.UnionWith(songs.Select(s => s.Key));
            var gone = new List<Bitmap>();
            foreach (string url in _npFlowArt.Keys.Where(u => !urls.Contains(u) && _npFlowArt[u].IsCompleted).ToList())
                if (_npFlowArt.Remove(url, out var download) && download is { IsCompletedSuccessfully: true, Result: { } bitmap }) gone.Add(bitmap);
            foreach (string key in _npFlowKept.Keys.Where(k => !keys.Contains(k)).ToList())
                if (_npFlowKept.Remove(key, out var bitmap)) gone.Add(bitmap);
            if (gone.Count > 0) _owner.DisposeWhenUnused(gone);
        }

        private async Task LoadFlowArtAsync(string url)
        {
            if (url.Length == 0 || _npFlowArt.ContainsKey(url)) return;
            var download = _owner.LoadThumbnailAsync(url, FlowArtWidth);
            _npFlowArt[url] = download;
            if (await download == null) return;
            if (_npFlowChange?.Known is { } known && known.ArtUrl == url) FinishFlowChange(animate: true);
            else foreach (int offset in _npFlowCards.Keys) ShowFlowCover(offset);
        }
    }
}
