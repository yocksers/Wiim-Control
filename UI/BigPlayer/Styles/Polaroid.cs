using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double PolaroidStageWidth = 1600;
        private const double PolaroidStageHeight = 900;
        private const double PolaroidBorder = 34;
        private const double PolaroidCaption = 170;
        private const double PolaroidFrameWidth = StageCover + PolaroidBorder * 2;
        private const double PolaroidFrameHeight = StageCover + PolaroidBorder + PolaroidCaption;
        private const double PolaroidFrameLeft = (PolaroidStageWidth - PolaroidFrameWidth) / 2;
        private const double PolaroidFrameTop = 40;
        private const double PolaroidPhoto = 200;
        private const double PolaroidSmallBorder = 12;
        private const double PolaroidSmallWidth = PolaroidPhoto + PolaroidSmallBorder * 2;
        private const double PolaroidSmallHeight = PolaroidPhoto + PolaroidSmallBorder + 60;
        private const int PolaroidHistoryMost = 8;
        private const int PolaroidArtPixels = 240;
        private const double PolaroidDropSeconds = 0.8;
        private static readonly FontFamily PolaroidHand = new("Ink Free, Segoe Print, Bradley Hand, Noteworthy, Comic Sans MS");
        private static readonly IBrush PolaroidPaper = new SolidColorBrush(Color.Parse("#F6F4EE"));
        private static readonly IBrush PolaroidInk = new SolidColorBrush(Color.Parse("#28282E"));
        private static readonly IBrush PolaroidInkSoft = new SolidColorBrush(Color.Parse("#5F5F69"));

        private static readonly (double Left, double Top, double Angle)[] PolaroidSlots =
        [
            (250, 210, 5), (1126, 40, 6), (60, 30, -7), (1306, 230, -5),
            (40, 440, 9), (1130, 450, 4), (230, 610, -4), (1310, 610, -8)
        ];

        private sealed record PolaroidShot(Control View, Bitmap Art, string ArtUrl, ScaleTransform Scale, RotateTransform Turn, TranslateTransform Shift, double Angle);
        private sealed record PolaroidPending(Bitmap Art, string ArtUrl, string Title, string Artist, DateTime Since);
        private const double PolaroidPendingSeconds = 6;
        private PolaroidPending? _npPolaroidPending;

        private readonly Canvas _npPolaroidHistory = new() { Width = PolaroidStageWidth, Height = PolaroidStageHeight, IsVisible = false };
        private readonly Border _npPolaroidFrame = new()
        {
            Width = PolaroidFrameWidth, Height = PolaroidFrameHeight, Background = PolaroidPaper, CornerRadius = new CornerRadius(2), IsVisible = false,
            BoxShadow = BoxShadows.Parse("0 16 50 0 #B0000000")
        };
        private readonly TextBlock _npPolaroidTitle = new()
        {
            FontFamily = PolaroidHand, FontSize = 44, Foreground = PolaroidInk, TextTrimming = TextTrimming.CharacterEllipsis
        };
        private readonly TextBlock _npPolaroidArtist = new()
        {
            FontFamily = PolaroidHand, FontSize = 28, Foreground = PolaroidInkSoft, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 0)
        };
        private readonly List<PolaroidShot> _npPolaroidShots = [];
        private readonly FrameTimer _npPolaroidTimer = new();
        private PolaroidShot? _npPolaroidDropping;
        private DateTime _npPolaroidDropStart;
        private string _npPolaroidIp = string.Empty;
        private string _npPolaroidSong = string.Empty;
        private string _npPolaroidSongTitle = string.Empty;
        private string _npPolaroidSongArtist = string.Empty;
        private string _npPolaroidSongArtUrl = string.Empty;
        private object? _npPolaroidArtSource;
        private Bitmap? _npPolaroidArt;
        private int _npPolaroidCount;

        private void BuildPolaroid()
        {
            _npPolaroidFrame.Child = new StackPanel
            {
                Margin = new Thickness(PolaroidBorder, PolaroidBorder + StageCover + 26, PolaroidBorder, 0),
                Children = { Loc.Keep(_npPolaroidTitle), Loc.Keep(_npPolaroidArtist) }
            };
            _npTitleCopies.Add(_npPolaroidTitle);
            _npArtistCopies.Add(_npPolaroidArtist);
            int cover = _npStage.Children.IndexOf(_npCoverCard);
            _npStage.Children.Insert(cover, _npPolaroidHistory);
            _npStage.Children.Insert(cover + 1, Place(_npPolaroidFrame, PolaroidFrameLeft, PolaroidFrameTop));
            BuildPolaroidSnapshot();
            _npPolaroidTimer.Host = _npPolaroidHistory;
            _npPolaroidTimer.Tick += (_, _) => StepPolaroidDrop();
        }

        private void ApplyPolaroidStyle(NowPlayingStyle style)
        {
            bool on = style == NowPlayingStyle.Polaroid;
            _npPolaroidHistory.IsVisible = _npPolaroidFrame.IsVisible = on;
            _npCoverShadow.IsVisible = !on;
            ApplyPolaroidCaption();
            ApplyPolaroidSnapshot();
            if (!on)
            {
                if (_npDevelop) EndArtFade();
                return;
            }
            _npCoverCard.Width = _npCoverCard.Height = StageCover;
            Canvas.SetLeft(_npCoverCard, PolaroidFrameLeft + PolaroidBorder);
            Canvas.SetTop(_npCoverCard, PolaroidFrameTop + PolaroidBorder);
        }

        private void ApplyPolaroidCaption() =>
            _npPolaroidTitle.IsVisible = _npPolaroidArtist.IsVisible = _owner.NowPlayingTextShown;

        private void UpdatePolaroidTrack(string ip, DeviceStatus status)
        {
            if (ip != _npPolaroidIp)
            {
                ClearPolaroidHistory();
                _npPolaroidIp = ip;
            }
            string song = $"{status.Title}\n{status.Artist}";
            if (song != _npPolaroidSong)
            {
                ResolvePolaroidPending(string.Empty);
                if (_npPolaroidSong.Length > 1 && _npPolaroidArt != null)
                    _npPolaroidPending = new PolaroidPending(_npPolaroidArt, _npPolaroidSongArtUrl, _npPolaroidSongTitle, _npPolaroidSongArtist, DateTime.UtcNow);
                else _npPolaroidArt?.Dispose();
                _npPolaroidArt = null;
                _npPolaroidArtSource = null;
                _npPolaroidSong = song;
                _npPolaroidSongTitle = status.Title;
                _npPolaroidSongArtist = status.Artist;
                _npPolaroidSongArtUrl = string.Empty;
            }
            if (status.ArtUrl.Length > 0) _npPolaroidSongArtUrl = status.ArtUrl;
            if (_npCover.Source is Bitmap art && !ReferenceEquals(art, _npPolaroidArtSource))
            {
                try
                {
                    var copy = art.CreateScaledBitmap(new PixelSize(PolaroidArtPixels, PolaroidArtPixels), BitmapInterpolationMode.HighQuality);
                    _npPolaroidArt?.Dispose();
                    _npPolaroidArt = copy;
                    _npPolaroidArtSource = art;
                }
                catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException) { }
            }
            CheckPolaroidPending();
            UpdatePolaroidSnapshot(status);
        }

        private void CheckPolaroidPending()
        {
            if (_npPolaroidPending is not { } pending) return;
            bool waited = (DateTime.UtcNow - pending.Since).TotalSeconds >= PolaroidPendingSeconds;
            if (_npPolaroidSongArtUrl.Length > 0 || waited) ResolvePolaroidPending(_npPolaroidSongArtUrl);
        }

        private void ResolvePolaroidPending(string currentArtUrl)
        {
            if (_npPolaroidPending is not { } pending) return;
            _npPolaroidPending = null;
            if (pending.ArtUrl.Length > 0 && pending.ArtUrl == currentArtUrl)
            {
                pending.Art.Dispose();
                return;
            }
            if (pending.ArtUrl.Length > 0)
                foreach (var twin in _npPolaroidShots.Where(s => s.ArtUrl == pending.ArtUrl).ToList()) RemovePolaroidShot(twin);
            AddPolaroidShot(pending.Art, pending.Title, pending.Artist, pending.ArtUrl);
        }

        private void RemovePolaroidShot(PolaroidShot shot)
        {
            if (ReferenceEquals(_npPolaroidDropping, shot)) SettlePolaroid(shot);
            _npPolaroidShots.Remove(shot);
            _npPolaroidHistory.Children.Remove(shot.View);
            shot.Art.Dispose();
        }

        private void AddPolaroidShot(Bitmap art, string title, string artist, string artUrl)
        {
            var slot = PolaroidSlots[_npPolaroidCount % PolaroidSlots.Length];
            _npPolaroidCount++;
            if (_npPolaroidShots.Count >= PolaroidHistoryMost) RemovePolaroidShot(_npPolaroidShots[0]);
            var scale = new ScaleTransform();
            var turn = new RotateTransform(slot.Angle);
            var shift = new TranslateTransform();
            var view = new Border
            {
                Width = PolaroidSmallWidth, Height = PolaroidSmallHeight, Background = PolaroidPaper, CornerRadius = new CornerRadius(2),
                BoxShadow = BoxShadows.Parse("0 8 20 0 #90000000"), ZIndex = _npPolaroidCount,
                RenderTransform = new TransformGroup { Children = { scale, turn, shift } },
                Child = new StackPanel
                {
                    Margin = new Thickness(PolaroidSmallBorder),
                    Children =
                    {
                        new Image { Source = art, Width = PolaroidPhoto, Height = PolaroidPhoto, Stretch = Stretch.UniformToFill },
                        Loc.Keep(new TextBlock
                        {
                            Text = title, FontFamily = PolaroidHand, FontSize = 20, Foreground = PolaroidInk, TextTrimming = TextTrimming.CharacterEllipsis,
                            Margin = new Thickness(0, 8, 0, 0)
                        }),
                        Loc.Keep(new TextBlock { Text = artist, FontFamily = PolaroidHand, FontSize = 14, Foreground = PolaroidInkSoft, TextTrimming = TextTrimming.CharacterEllipsis })
                    }
                }
            };
            _npPolaroidHistory.Children.Add(Place(view, slot.Left, slot.Top));
            var shot = new PolaroidShot(view, art, artUrl, scale, turn, shift, slot.Angle);
            _npPolaroidShots.Add(shot);
            if (NpStyle != NowPlayingStyle.Polaroid || !_npOverlay.IsVisible) return;
            if (_npPolaroidDropping is { } running) SettlePolaroid(running);
            _npPolaroidDropping = shot;
            _npPolaroidDropStart = DateTime.UtcNow;
            StepPolaroidDrop();
            _npPolaroidTimer.Start();
        }

        private void StepPolaroidDrop()
        {
            if (_npPolaroidDropping is not { } shot)
            {
                _npPolaroidTimer.Stop();
                return;
            }
            double p = Math.Clamp((DateTime.UtcNow - _npPolaroidDropStart).TotalSeconds / PolaroidDropSeconds, 0, 1);
            double eased = new CubicEaseInOut().Ease(p);
            double startScale = PolaroidFrameWidth / PolaroidSmallWidth;
            double fromX = PolaroidStageWidth / 2 - (Canvas.GetLeft(shot.View) + PolaroidSmallWidth / 2);
            double fromY = PolaroidFrameTop + PolaroidFrameHeight / 2 - (Canvas.GetTop(shot.View) + PolaroidSmallHeight / 2);
            double scale = startScale + (1 - startScale) * eased;
            shot.Scale.ScaleX = shot.Scale.ScaleY = scale;
            shot.Turn.Angle = shot.Angle * eased;
            shot.Shift.X = fromX * (1 - eased);
            shot.Shift.Y = fromY * (1 - eased);
            if (p < 1) return;
            SettlePolaroid(shot);
        }

        private void SettlePolaroid(PolaroidShot shot)
        {
            shot.Scale.ScaleX = shot.Scale.ScaleY = 1;
            shot.Turn.Angle = shot.Angle;
            shot.Shift.X = shot.Shift.Y = 0;
            if (ReferenceEquals(_npPolaroidDropping, shot)) _npPolaroidDropping = null;
            if (_npPolaroidDropping == null) _npPolaroidTimer.Stop();
        }

        private void ClearPolaroidHistory()
        {
            if (_npPolaroidDropping is { } running) SettlePolaroid(running);
            foreach (var shot in _npPolaroidShots) shot.Art.Dispose();
            _npPolaroidShots.Clear();
            _npPolaroidPending?.Art.Dispose();
            _npPolaroidPending = null;
            _npPolaroidHistory.Children.Clear();
            _npPolaroidArt?.Dispose();
            _npPolaroidArt = null;
            _npPolaroidArtSource = null;
            _npPolaroidSong = string.Empty;
            _npPolaroidSongArtUrl = string.Empty;
            _npPolaroidCount = 0;
        }
    }
}
