using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double NixieStageWidth = 1600;
        private const double NixieStageHeight = 900;
        private const double NixieCoverSize = 150;
        private const double NixieCoverMargin = 48;
        private const double NixieBarWidth = 900;
        private const int NixieSegments = 20;
        private const int NixieVolumeStep = 100 / NixieSegments;
        private static readonly Color NixieEmber = Color.FromRgb(255, 106, 16);
        private static readonly Color NixieCore = Color.FromRgb(255, 148, 64);
        private static readonly IBrush NixieCoreBrush = new SolidColorBrush(NixieCore);
        private static readonly IBrush NixieEmberBrush = new SolidColorBrush(NixieEmber);
        private static readonly IBrush NixieIconOn = new SolidColorBrush(Color.FromRgb(255, 168, 80));
        private static readonly IBrush NixieIconIdle = new SolidColorBrush(Color.FromRgb(224, 122, 48));
        private static readonly IBrush NixieIconOff = new SolidColorBrush(Color.FromArgb(110, 200, 110, 60));
        private static readonly IBrush NixieSegmentOn = new SolidColorBrush(Color.FromRgb(255, 138, 48));
        private static readonly IBrush NixieSegmentMuted = new SolidColorBrush(Color.FromArgb(120, 200, 120, 70));
        private static readonly IBrush NixieSegmentOff = new SolidColorBrush(Color.FromArgb(40, 255, 120, 40));
        private static readonly IBrush NixieSegmentEdge = new SolidColorBrush(Color.FromArgb(70, 255, 200, 150));
        private static readonly BoxShadows NixieGlowShadow = new(new BoxShadow { Blur = 12, Color = Color.FromArgb(230, 255, 106, 16) });
        private static readonly FuncControlTemplate<Button> NixieButtonTemplate = new((button, _) => new ContentPresenter
        {
            Name = "PART_ContentPresenter", Background = Brushes.Transparent,
            [!ContentPresenter.ContentProperty] = button[!ContentControl.ContentProperty]
        });

        private sealed record NixieCap(Button Button, Ellipse Halo, PathIcon Icon, DropShadowEffect Glow, bool Main)
        {
            public bool On { get; set; } = true;
        }

        private readonly Grid _npNixie = new() { Width = NixieStageWidth, Height = NixieStageHeight, IsVisible = false };
        private readonly Border _npNixieShade = new()
        {
            IsVisible = false, IsHitTestVisible = false, Opacity = 0.62,
            Background = new RadialGradientBrush
            {
                GradientStops = { new GradientStop(Color.FromArgb(210, 36, 21, 12), 0), new GradientStop(Color.FromArgb(240, 10, 6, 4), 1) }
            }
        };
        private readonly NixieReadout _npNixieClock = new() { TubeWidth = 120, TubeHeight = 210, HorizontalAlignment = HorizontalAlignment.Center };
        private readonly NixieReadout _npNixieTimes = new() { TubeWidth = 62, TubeHeight = 108, HorizontalAlignment = HorizontalAlignment.Center };
        private const double NixieArtTubeWidth = 88;
        private const double NixieArtTubeHeight = 108;
        private const double NixieArtTubeGap = 30;
        private readonly Image _npNixieArt = new() { Stretch = Stretch.UniformToFill };
        private readonly StackPanel _npNixieArtTube = new() { VerticalAlignment = VerticalAlignment.Top, IsVisible = false };
        private readonly Grid _npNixieTimesRow = new() { Width = NixieStageWidth, ColumnDefinitions = new ColumnDefinitions("*,Auto,*"), Margin = new Thickness(0, 28, 0, 0) };
        private readonly TextBlock _npNixieTitle = NixieText(34, NixieCoreBrush, 4, 14, 1);
        private readonly TextBlock _npNixieSubtitle = NixieText(17, new SolidColorBrush(Color.FromArgb(200, 255, 190, 130)), 3, 10, 0.8);
        private readonly Border _npNixiePlate = new();
        private readonly Border _npNixieSeek = new();
        private readonly Border _npNixieSeekFill = new() { Height = 6, CornerRadius = new CornerRadius(3), Background = NixieEmberBrush, BoxShadow = NixieGlowShadow };
        private readonly Border _npNixieKnob = new()
        {
            Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = new SolidColorBrush(Color.FromRgb(255, 176, 96)),
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 14, Spread = 1, Color = Color.FromArgb(255, 255, 106, 16) })
        };
        private readonly Border[] _npNixieSegments = new Border[NixieSegments];
        private readonly TextBlock _npNixieVolumeValue = NixieText(26, NixieCoreBrush, 2, 10, 1);
        private readonly DispatcherTimer _npNixieClockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
        private StackPanel? _npNixieButtons;
        private StackPanel? _npNixieVolume;
        private NixieCap? _npNixiePlay;
        private NixieCap? _npNixieShuffle;
        private NixieCap? _npNixieRepeat;
        private NixieCap? _npNixiePrevious;
        private NixieCap? _npNixieNext;
        private NixieCap? _npNixieMute;
        private bool _npNixieSeeking;
        private string _npNixieVolumeShown = string.Empty;

        private static TextBlock NixieText(double size, IBrush brush, double spacing, double blur, double glow) => Loc.Keep(new TextBlock
        {
            FontSize = size, FontWeight = FontWeight.Light, Foreground = brush, LetterSpacing = spacing, HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = NixieBarWidth - 80,
            Effect = new DropShadowEffect { BlurRadius = blur, OffsetX = 0, OffsetY = 0, Color = NixieEmber, Opacity = glow },
            CacheMode = new BitmapCache()
        });

        private void BuildNixie()
        {
            _owner.MakeTimeToggle(_npNixieTimes, UpdateNixieProgress);
            _npNixieClockTimer.Tick += (_, _) => UpdateNixieClock();
            _npNixiePlate.Width = NixieBarWidth;
            _npNixiePlate.Height = 92;
            _npNixiePlate.CornerRadius = new CornerRadius(46);
            _npNixiePlate.Margin = new Thickness(0, 30, 0, 0);
            _npNixiePlate.HorizontalAlignment = HorizontalAlignment.Center;
            _npNixiePlate.BorderBrush = new SolidColorBrush(Color.FromArgb(55, 255, 230, 200));
            _npNixiePlate.BorderThickness = new Thickness(1.5);
            _npNixiePlate.Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.FromArgb(235, 40, 22, 12), 0), new GradientStop(Color.FromArgb(235, 24, 14, 8), 1) }
            };
            _npNixiePlate.Child = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Children = { _npNixieTitle, _npNixieSubtitle }
            };
            var stack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                Children = { _npNixieClock, BuildNixieTimesRow(), _npNixiePlate, BuildNixieSeek(), BuildNixieButtons(), BuildNixieVolume() }
            };
            _npCover.PropertyChanged += (_, e) =>
            {
                if (e.Property == Image.SourceProperty) _npNixieArt.Source = _npCover.Source;
                if (e.Property == Image.SourceProperty || e.Property == IsVisibleProperty) ApplyNixieArt();
            };
            _npNixie.Children.Add(stack);
            _npStage.Children.Add(_npNixie);
            Grid.SetRowSpan(_npNixieShade, 2);
            UpdateNixieClock();
        }

        private Control BuildNixieTimesRow()
        {
            const double width = NixieArtTubeWidth, height = NixieArtTubeHeight;
            static LinearGradientBrush Across(params (byte Alpha, byte R, byte G, byte B, double Offset)[] stops)
            {
                var brush = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative) };
                foreach (var (alpha, r, g, b, offset) in stops) brush.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, r, g, b), offset));
                return brush;
            }
            _npNixieArtTube.Children.Add(new Border
            {
                Width = width, Height = height, CornerRadius = new CornerRadius(width / 2, width / 2, 8, 8), ClipToBounds = true,
                BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 230, 200)), BorderThickness = new Thickness(1.5),
                Background = new SolidColorBrush(Color.FromRgb(34, 20, 12)),
                Child = new Panel
                {
                    Children =
                    {
                        _npNixieArt,
                        new Border { Background = new SolidColorBrush(Color.FromArgb(70, 255, 120, 30)) },
                        new Border { Background = Across((120, 20, 10, 5, 0), (0, 0, 0, 0, 0.3), (0, 0, 0, 0, 0.7), (120, 20, 10, 5, 1)) },
                        new Border
                        {
                            Width = width * 0.16, Margin = new Thickness(width * 0.12, 9, 0, 15), HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(6),
                            Background = Across((0, 255, 255, 255, 0), (60, 255, 255, 255, 0.5), (0, 255, 255, 255, 1))
                        }
                    }
                }
            });
            _npNixieArtTube.Children.Add(new Border
            {
                Width = width + 14, Height = height * 0.11, CornerRadius = new CornerRadius(4), Margin = new Thickness(-7, 0),
                Background = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Color.FromRgb(58, 58, 58), 0), new GradientStop(Color.FromRgb(21, 21, 21), 1) }
                }
            });
            Grid.SetColumn(_npNixieTimes, 1);
            _npNixieTimesRow.Children.Add(_npNixieArtTube);
            _npNixieTimesRow.Children.Add(_npNixieTimes);
            return _npNixieTimesRow;
        }

        private void ApplyNixieArt()
        {
            if (!IsNixie(NpStyle)) return;
            var place = _owner.NixieArtwork;
            _npCoverCard.IsVisible = place == NixieArtPlace.Corner;
            _npNixieArtTube.IsVisible = place == NixieArtPlace.Tube && _npNixieArt.Source != null && _npCover.IsVisible;
            LayoutNixieTimesRow();
        }

        private void LayoutNixieTimesRow()
        {
            bool times = _npNixieTimes.IsVisible;
            Grid.SetColumn(_npNixieArtTube, times ? 0 : 1);
            _npNixieArtTube.HorizontalAlignment = times ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            _npNixieArtTube.Margin = new Thickness(0, 0, times ? NixieArtTubeGap : 0, 0);
            _npNixieTimesRow.IsVisible = times || _npNixieArtTube.IsVisible;
        }

        private Control BuildNixieSeek()
        {
            var track = new Canvas { Width = NixieBarWidth, Height = 30 };
            track.Children.Add(Place(new Border
            {
                Width = NixieBarWidth, Height = 6, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromArgb(50, 255, 140, 60))
            }, 0, 12));
            track.Children.Add(Place(_npNixieSeekFill, 0, 12));
            track.Children.Add(Place(_npNixieKnob, -9, 6));
            _npNixieSeek.Background = Brushes.Transparent;
            _npNixieSeek.Child = track;
            _npNixieSeek.Cursor = new Cursor(StandardCursorType.Hand);
            _npNixieSeek.HorizontalAlignment = HorizontalAlignment.Center;
            _npNixieSeek.Margin = new Thickness(0, 14, 0, 0);
            ToolTip.SetTip(_npNixieSeek, "Click or drag to jump in the song");
            HookDrag(_npNixieSeek, track, SeekNixie);
            return _npNixieSeek;
        }

        private NixieCap MakeNixieCap(StreamGeometry icon, double size, double iconSize, string tip, Func<string, Task> action, bool main = false)
        {
            var halo = new Ellipse
            {
                Width = size * 0.9, Height = size * 0.9,
                Fill = new RadialGradientBrush { GradientStops = { new GradientStop(Color.FromArgb(255, 255, 110, 20), 0), new GradientStop(Color.FromArgb(0, 255, 80, 0), 1) } }
            };
            var glow = new DropShadowEffect { BlurRadius = 10, OffsetX = 0, OffsetY = 0, Color = NixieEmber, Opacity = 0.9 };
            var path = new PathIcon { Data = icon, Width = iconSize, Height = iconSize, Effect = glow, CacheMode = new BitmapCache() };
            var body = new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size / 2),
                BorderBrush = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Color.FromRgb(122, 102, 80), 0), new GradientStop(Color.FromRgb(42, 32, 24), 1) }
                },
                BorderThickness = new Thickness(2),
                Background = new RadialGradientBrush
                {
                    Center = new RelativePoint(0.4, 0.3, RelativeUnit.Relative), GradientOrigin = new RelativePoint(0.4, 0.3, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Color.FromRgb(58, 42, 30), 0), new GradientStop(Color.FromRgb(18, 11, 7), 1) }
                },
                BoxShadow = new BoxShadows(new BoxShadow { Blur = 16, OffsetY = 4, Color = Color.FromArgb(180, 0, 0, 0) }),
                Child = new Panel { Children = { halo, path } }
            };
            var button = new Button
            {
                Template = NixieButtonTemplate, Content = body, Margin = new Thickness(14, 0), Cursor = new Cursor(StandardCursorType.Hand),
                VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent
            };
            ToolTip.SetTip(button, tip);
            var cap = new NixieCap(button, halo, path, glow, main);
            button.Click += async (_, _) =>
            {
                if (_npIp is not { } ip || await RefuseLockedAsync(ip)) return;
                await action(ip);
            };
            button.PointerEntered += (_, _) => ShowNixieCap(cap);
            button.PointerExited += (_, _) => ShowNixieCap(cap);
            ShowNixieCap(cap);
            return cap;
        }

        private static void ShowNixieCap(NixieCap cap)
        {
            bool hover = cap.Button.IsPointerOver;
            cap.Icon.Foreground = !cap.On ? NixieIconOff : cap.Main || hover ? NixieIconOn : NixieIconIdle;
            cap.Glow.Opacity = cap.On ? 0.9 : 0.2;
            cap.Halo.Opacity = (cap.Main ? 0.47 : cap.On ? 0.16 : 0.08) + (hover ? 0.25 : 0);
        }

        private static void SetNixieCap(NixieCap? cap, bool on)
        {
            if (cap == null || cap.On == on) return;
            cap.On = on;
            ShowNixieCap(cap);
        }

        private Control BuildNixieButtons()
        {
            _npNixieShuffle = MakeNixieCap(Icons.Shuffle, 58, 24, "Shuffle", ToggleShuffleAsync);
            _npNixiePlay = MakeNixieCap(Icons.Play, 88, 38, "Play or pause", ip => TransportAsync(ip, "onepause"), main: true);
            _npNixieRepeat = MakeNixieCap(Icons.Repeat, 58, 24, "Repeat", CycleRepeatAsync);
            _npNixiePrevious = MakeNixieCap(Icons.Previous, 68, 30, "Previous", ip => TransportAsync(ip, "prev"));
            _npNixieNext = MakeNixieCap(Icons.Next, 68, 30, "Next", ip => TransportAsync(ip, "next"));
            _npNixieButtons = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 26, 0, 0),
                Children =
                {
                    _npNixieShuffle.Button,
                    _npNixiePrevious.Button,
                    _npNixiePlay.Button,
                    _npNixieNext.Button,
                    _npNixieRepeat.Button
                }
            };
            return _npNixieButtons;
        }

        private Control BuildNixieVolume()
        {
            _npNixieMute = MakeNixieCap(Icons.Volume, 44, 22, "Mute", ToggleDeviceMuteAsync);
            _npNixieMute.Button.Margin = new Thickness(0, 0, 4, 0);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < NixieSegments; i++)
            {
                _npNixieSegments[i] = new Border
                {
                    Width = 14, Height = 22, CornerRadius = new CornerRadius(3), Background = NixieSegmentOff, BorderBrush = NixieSegmentEdge, BorderThickness = new Thickness(1)
                };
                row.Children.Add(_npNixieSegments[i]);
            }
            var hit = new Border { Background = Brushes.Transparent, Child = row, Cursor = new Cursor(StandardCursorType.Hand), Padding = new Thickness(0, 8) };
            ToolTip.SetTip(hit, "Click or drag to set the volume");
            HookDrag(hit, row, SetNixieVolume);
            _npNixieVolumeValue.HorizontalAlignment = HorizontalAlignment.Left;
            _npNixieVolumeValue.VerticalAlignment = VerticalAlignment.Center;
            _npNixieVolumeValue.Width = 56;
            _npNixieVolume = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(56, 22, 0, 0),
                Children = { _npNixieMute.Button, hit, _npNixieVolumeValue }
            };
            return _npNixieVolume;
        }

        private static bool IsNixie(NowPlayingStyle style) => style == NowPlayingStyle.Nixie;

        private void ApplyNixieStyle(NowPlayingStyle style)
        {
            bool on = IsNixie(style);
            _npNixie.IsVisible = _npNixieShade.IsVisible = on;
            ApplyNixieText();
            UpdateNixieClockTimer();
            if (!on) return;
            ApplyNixieArt();
            _npCoverCard.Width = _npCoverCard.Height = NixieCoverSize;
            _npCoverPlaceholder.Width = _npCoverPlaceholder.Height = 64;
            Canvas.SetLeft(_npCoverCard, NixieCoverMargin);
            Canvas.SetTop(_npCoverCard, NixieStageHeight - NixieCoverSize - NixieCoverMargin);
            UpdateNixieClock();
            UpdateNixieProgress();
            UpdateNixieVolume(force: true);
        }

        private Task SetNixieArtwork(NixieArtPlace place)
        {
            _owner.NixieArtwork = place;
            ApplyNixieArt();
            return Task.CompletedTask;
        }

        private void UpdateNixieClockTimer()
        {
            if (NpShowing && IsNixie(NpStyle))
            {
                UpdateNixieClock();
                _npNixieClockTimer.Start();
            }
            else _npNixieClockTimer.Stop();
        }

        private void UpdateNixieClock()
        {
            var now = DateTime.Now;
            bool fullDay = _owner.NowPlayingClockHours == TwentyFourHourClock ||
                           (_owner.NowPlayingClockHours == SystemClock && FlipClock.SystemTwentyFourHour);
            _npNixieClock.Text = fullDay
                ? now.ToString("HH:mm", CultureInfo.InvariantCulture)
                : now.ToString("h:mm", CultureInfo.InvariantCulture).PadLeft(5);
        }

        private void ApplyNixieText()
        {
            bool shown = _owner.NowPlayingTextShown;
            _npNixiePlate.IsVisible = shown;
        }

        private void UpdateNixieTrack(DeviceStatus status)
        {
            var culture = CultureInfo.CurrentCulture;
            _npNixieTitle.Text = status.Title.Trim().ToUpper(culture);
            var parts = new[] { status.Artist, status.Album }.Select(p => p.Trim()).Where(p => p.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            _npNixieSubtitle.Text = string.Join("  ·  ", parts).ToUpper(culture);
            _npNixieSubtitle.IsVisible = parts.Count > 0;
            if (_npNixiePlay != null) _npNixiePlay.Icon.Data = status.IsPlaying ? Icons.Pause : Icons.Play;
            var (shuffle, repeat) = ParseLoop(status.Loop);
            SetNixieCap(_npNixieShuffle, shuffle);
            SetNixieCap(_npNixieRepeat, repeat != 0);
            if (_npNixieRepeat != null)
            {
                _npNixieRepeat.Icon.Data = repeat == 1 ? Icons.RepeatOnce : Icons.Repeat;
                ToolTip.SetTip(_npNixieRepeat.Button, repeat switch { 1 => "Repeat one", 2 => "Repeat all", _ => "Repeat" });
            }
            if (_npControls is { } c)
            {
                foreach (var (cap, part) in new[] { (_npNixieShuffle, c.Shuffle), (_npNixiePrevious, c.Previous), (_npNixiePlay, c.PlayPause), (_npNixieNext, c.Next), (_npNixieRepeat, c.Repeat) })
                    if (cap != null) cap.Button.IsVisible = part.IsVisible;
            }
            UpdateNixieProgress();
            UpdateNixieVolume();
        }

        private void UpdateNixieProgress()
        {
            if (!_npNixie.IsVisible || _npControls is not { } c) return;
            double maximum = c.Position.Maximum, value = c.Position.Value;
            bool timed = NpTimed && maximum > 0;
            _npNixieTimes.IsVisible = timed;
            _npNixieSeek.IsVisible = timed && _owner.NowPlayingSeekBar;
            LayoutNixieTimesRow();
            if (!timed) return;
            if (!_npNixieSeeking)
            {
                _npNixieTimes.Text = $"{_owner.ElapsedText(value, maximum)}/{FormatTime((int)maximum)}";
                ShowNixieSeek(Math.Clamp(value / maximum, 0, 1));
            }
        }

        private void ShowNixieSeek(double fraction)
        {
            double width = NixieBarWidth * fraction;
            _npNixieSeekFill.Width = width;
            Canvas.SetLeft(_npNixieKnob, width - _npNixieKnob.Width / 2);
        }

        private void SeekNixie(double fraction, bool done)
        {
            if (_npControls is not { } c || c.Position.Maximum <= 0 || _npIp is not { } ip) return;
            int seconds = (int)Math.Round(fraction * c.Position.Maximum);
            _npNixieSeeking = !done;
            ShowNixieSeek(fraction);
            _npNixieTimes.Text = $"{_owner.ElapsedText(seconds, c.Position.Maximum)}/{FormatTime((int)c.Position.Maximum)}";
            if (!done) return;
            c.Position.Value = seconds;
            _ = SeekAsync(ip, seconds);
        }

        private void SetNixieVolume(double fraction, bool done)
        {
            if (_npVolume is not { } volume) return;
            int value = Math.Clamp((int)Math.Round(fraction * 100), 0, 100);
            if (volume.Slider.Value != value) volume.Slider.Value = value;
            UpdateNixieVolume(force: true);
        }

        private void UpdateNixieVolume(bool force = false)
        {
            if (!_npNixie.IsVisible || _npVolume is not { } volume || _npIp is not { } ip) return;
            int value = volume.Slider.Value;
            bool muted = _volumes.TryGetValue(TargetOf(ip), out var level) && level.Muted;
            string shown = $"{value}|{muted}";
            if (!force && shown == _npNixieVolumeShown) return;
            _npNixieVolumeShown = shown;
            int lit = (int)Math.Ceiling(value / (double)NixieVolumeStep);
            for (int i = 0; i < NixieSegments; i++)
            {
                bool on = i < lit;
                var segment = _npNixieSegments[i];
                segment.Background = !on ? NixieSegmentOff : muted ? NixieSegmentMuted : NixieSegmentOn;
                segment.BorderThickness = new Thickness(on ? 0 : 1);
                segment.BoxShadow = on && !muted ? NixieGlowShadow : default;
            }
            _npNixieVolumeValue.Text = value.ToString(CultureInfo.InvariantCulture);
            _npNixieVolumeValue.Opacity = muted ? 0.5 : 1;
            if (_npNixieMute != null)
            {
                _npNixieMute.Icon.Data = muted ? Icons.Mute : Icons.Volume;
                ToolTip.SetTip(_npNixieMute.Button, muted ? "Unmute" : "Mute");
            }
        }

        private void ApplyNixieControls()
        {
            bool shown = NpControlsShown;
            if (_npNixieButtons != null) _npNixieButtons.IsVisible = shown;
            if (_npNixieVolume != null) _npNixieVolume.IsVisible = shown && _owner.NowPlayingVolumeBar;
            UpdateNixieProgress();
        }
    }
}
