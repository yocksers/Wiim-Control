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
        private const double NextUpSize = 160;
        private const double NextUpGap = 36;
        private const double NextUpRoom = NextUpGap + NextUpSize;

        private readonly Image _npNextArt = new() { Stretch = Stretch.UniformToFill, IsVisible = false };
        private readonly PathIcon _npNextIcon = new()
        {
            Data = Icons.Music, Width = 44, Height = 44, Foreground = NpQueueMuted,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        private readonly TextBlock _npNextTitle = Loc.Keep(new TextBlock
        {
            FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = NpQueueText, TextTrimming = TextTrimming.CharacterEllipsis
        });
        private readonly TextBlock _npNextArtist = Loc.Keep(new TextBlock { FontSize = 14, Foreground = NpQueueMuted, TextTrimming = TextTrimming.CharacterEllipsis });
        private StackPanel? _npNextCard;
        private Border? _npNextPicture;
        private string? _npNextReason;
        private readonly TextBlock _npNextReasonText = new() { FontSize = 14, Foreground = NpQueueText, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        private QueueEntry? _npNextEntry;
        private string _npNextArtUrl = string.Empty;
        private Bitmap? _npNextBitmap;
        private int _npNextArtVersion;
        private bool _npNextMargin;
        private double _npStageHeadroom;
        private const double NextUpFlipSeconds = 0.7;
        private const double NextUpFastestFrame = 0.008;
        private static readonly TimeSpan NextUpArtWait = TimeSpan.FromSeconds(2);
        private readonly Rotate3DTransform _npNextFlip = new() { Depth = 520 };
        private readonly DispatcherTimer _npNextFlipTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
        private QueueEntry? _npNextTarget;
        private QueueEntry? _npNextFlipEntry;
        private Bitmap? _npNextFlipBitmap;
        private DateTime _npNextFlipStart;
        private bool _npNextFlipSwapped;
        private int _npNextLoadVersion;

        private static bool NextUpAllowed(NowPlayingStyle style) => style is NowPlayingStyle.Cover or NowPlayingStyle.Vinyl or NowPlayingStyle.BigVinyl
            or NowPlayingStyle.Cassette or NowPlayingStyle.Cd or NowPlayingStyle.Gatefold;

        private bool NextUpShown => _owner.NowPlayingNextUp && NextUpAllowed(NpStyle);

        private Control BuildNextUpCard()
        {
            var picture = new Border
            {
                Width = NextUpSize, Height = NextUpSize, CornerRadius = new CornerRadius(CoverCorner), ClipToBounds = true, Background = NpQueueArt,
                Child = new Panel { Children = { _npNextIcon, _npNextArt } }
            };
            var shadow = new Border
            {
                CornerRadius = new CornerRadius(CoverCorner), Child = picture, RenderTransform = _npNextFlip,
                BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 8, Blur = 24, Color = Color.FromArgb(140, 0, 0, 0) })
            };
            _npNextFlipTimer.Tick += (_, _) => StepNextUpFlip();
            var label = new TextBlock
            {
                Text = Loc.T("Up next").ToUpper(System.Globalization.CultureInfo.CurrentCulture), FontSize = 12, FontWeight = FontWeight.SemiBold,
                Foreground = NpQueueMuted
            };
            _npNextCard = new StackPanel
            {
                Width = NextUpSize, Spacing = 2, IsVisible = false,
                Children = { label, _npNextTitle, _npNextArtist, _npNextReasonText, new Border { Height = 8 }, shadow }
            };
            _npNextPicture = shadow;
            Canvas.SetBottom(_npNextCard, 0);
            return _npNextCard;
        }

        private Task SetNowPlayingNextUp(bool show)
        {
            _owner.NowPlayingNextUp = show;
            ApplyQueueState();
            return Task.CompletedTask;
        }

        private void SetNextUp(QueueEntry? entry, string? reason = null)
        {
            string? why = entry == null ? reason : null;
            if (why != _npNextReason)
            {
                _npNextReason = why;
                if (entry == null && _npNextEntry == null) ApplyNextUp();
            }
            _npNextTarget = entry;
            if (_npNextFlipTimer.IsEnabled) return;
            if (entry == _npNextEntry)
            {
                _npNextLoadVersion++;
                return;
            }
            bool animate = entry != null && _npNextEntry != null && _npNextCard?.IsVisible == true && _npOverlay.IsVisible && NextUpShown;
            if (!animate)
            {
                _npNextLoadVersion++;
                _npNextEntry = entry;
                ApplyNextUp();
                return;
            }
            _ = FlipNextUpToAsync(entry!);
        }

        private async Task FlipNextUpToAsync(QueueEntry entry)
        {
            int version = ++_npNextLoadVersion;
            Bitmap? bitmap = null;
            if (entry.ArtUrl.Length > 0)
            {
                var load = _owner.LoadThumbnailAsync(entry.ArtUrl, 320, () => version == _npNextLoadVersion);
                await Task.WhenAny(load, Task.Delay(NextUpArtWait));
                if (load.IsCompletedSuccessfully) bitmap = load.Result;
                else _ = DisposeLateAsync(load);
            }
            if (version != _npNextLoadVersion || _npNextFlipTimer.IsEnabled)
            {
                bitmap?.Dispose();
                return;
            }
            _npNextFlipEntry = entry;
            _npNextFlipBitmap = bitmap;
            _npNextFlipSwapped = false;
            _npNextFlipStart = DateTime.UtcNow;
            _npNextFlipTimer.Interval = TimeSpan.FromSeconds(Math.Max(FrameTimer.CappedFrame, NextUpFastestFrame));
            _npNextFlipTimer.Start();
        }

        private static async Task DisposeLateAsync(Task<Bitmap?> load) => (await load)?.Dispose();

        private void StepNextUpFlip()
        {
            double progress = Math.Clamp((DateTime.UtcNow - _npNextFlipStart).TotalSeconds / NextUpFlipSeconds, 0, 1);
            double angle = Ease(progress) * 180;
            if (!_npNextFlipSwapped && angle >= 90) SwapNextUpFace();
            _npNextFlip.AngleX = angle < 90 ? -angle : 180 - angle;
            if (progress < 1) return;
            EndNextUpFlip();
            if (_npNextTarget != _npNextEntry) SetNextUp(_npNextTarget);
        }

        private void SwapNextUpFace()
        {
            _npNextFlipSwapped = true;
            if (_npNextFlipEntry is not { } entry) return;
            _npNextArtVersion++;
            var old = _npNextBitmap;
            _npNextBitmap = _npNextFlipBitmap;
            _npNextFlipBitmap = null;
            _npNextArtUrl = _npNextBitmap != null ? entry.ArtUrl : string.Empty;
            _npNextArt.Source = _npNextBitmap;
            _npNextArt.IsVisible = _npNextBitmap != null;
            _npNextIcon.IsVisible = _npNextBitmap == null;
            old?.Dispose();
            _npNextEntry = entry;
            ApplyNextUp();
        }

        private void EndNextUpFlip()
        {
            _npNextFlipTimer.Stop();
            _npNextFlip.AngleX = 0;
            _npNextFlipEntry = null;
            _npNextFlipBitmap?.Dispose();
            _npNextFlipBitmap = null;
        }

        private void ClearNextUp()
        {
            _npNextReason = null;
            EndNextUpFlip();
            _npNextLoadVersion++;
            _npNextTarget = null;
            _npNextEntry = null;
            ApplyNextUp();
        }

        private void ApplyNextUp()
        {
            if (_npNextCard == null) return;
            var entry = NextUpShown ? _npNextEntry : null;
            string? reason = NextUpShown && entry == null ? _npNextReason : null;
            bool show = entry != null || reason != null;
            _npNextMargin = show;
            ApplyStageMargin();
            _npNextCard.IsVisible = show;
            Canvas.SetLeft(_npNextCard, _npStage.Width + NextUpGap);
            _npNextReasonText.IsVisible = reason != null;
            _npNextTitle.IsVisible = _npNextArtist.IsVisible = entry != null;
            if (_npNextPicture != null) _npNextPicture.IsVisible = entry != null;
            if (entry == null)
            {
                _npNextReasonText.Text = reason == null ? string.Empty : Loc.T(reason);
                ToolTip.SetTip(_npNextCard, null);
                ShowNextUpArt(string.Empty);
                return;
            }
            _npNextTitle.Text = entry.Title.Length > 0 ? entry.Title : "(untitled)";
            _npNextArtist.Text = entry.Artist;
            _npNextArtist.IsVisible = entry.Artist.Length > 0;
            ToolTip.SetTip(_npNextCard, entry.Artist.Length > 0 ? $"{entry.Title} · {entry.Artist}" : entry.Title);
            ShowNextUpArt(entry.ArtUrl);
        }

        private void ApplyStageMargin()
        {
            double room = _npNextMargin ? NextUpRoom : 0;
            var margin = new Thickness(ShadowRoom.Left + room, ShadowRoom.Top + _npStageHeadroom, ShadowRoom.Right + room, ShadowRoom.Bottom);
            if (_npStage.Margin == margin) return;
            bool wide = _npStage.Margin.Left != margin.Left;
            _npStage.Margin = margin;
            if (!wide) return;
            PlaceUnderControls();
            Dispatcher.UIThread.Post(LayoutLyrics, DispatcherPriority.Background);
        }

        private void ShowNextUpArt(string url)
        {
            if (url == _npNextArtUrl) return;
            _npNextArtUrl = url;
            int version = ++_npNextArtVersion;
            var old = _npNextBitmap;
            _npNextBitmap = null;
            _npNextArt.Source = null;
            _npNextArt.IsVisible = false;
            _npNextIcon.IsVisible = true;
            old?.Dispose();
            if (url.Length > 0) _ = LoadNextUpArtAsync(url, version);
        }

        private async Task LoadNextUpArtAsync(string url, int version)
        {
            var bitmap = await _owner.LoadThumbnailAsync(url, 320, () => version == _npNextArtVersion);
            if (bitmap == null) return;
            if (version != _npNextArtVersion)
            {
                bitmap.Dispose();
                return;
            }
            _npNextBitmap = bitmap;
            _npNextArt.Source = bitmap;
            _npNextArt.IsVisible = true;
            _npNextIcon.IsVisible = false;
        }
    }
}
