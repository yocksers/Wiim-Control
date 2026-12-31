using Avalonia;
using Avalonia.Rendering.Composition;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const int LyricsLeadMs = 200;
        private const int LastWordMs = 600;
        private const double WordEdge = 0.06;
        private static readonly TimeSpan LineLyricsTick = TimeSpan.FromMilliseconds(200);
        private static readonly TimeSpan WordLyricsTick = TimeSpan.FromMilliseconds(40);
        private const int LyricsAutoRetries = 3;
        private static readonly TimeSpan LyricsRetryDelay = TimeSpan.FromSeconds(15);
        private static readonly IBrush LyricDim = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255));
        private static readonly IBrush LyricsPanelBackground = new SolidColorBrush(Color.FromArgb(56, 0, 0, 0));

        private readonly Button _npLyricsButton = new();
        private readonly Button _npLyricsDelayButton = new() { Content = "Delay" };
        private readonly Border _npLyricsPanel = new()
        {
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 76, 32, 40), Padding = new Thickness(28, 20),
            CornerRadius = new CornerRadius(18), Background = LyricsPanelBackground, IsVisible = false
        };
        private readonly Panel _npLyricsSynced = new()
        {
            ClipToBounds = true, IsVisible = false,
            OpacityMask = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.Black, 0.14),
                    new GradientStop(Colors.Black, 0.86), new GradientStop(Colors.Transparent, 1)
                }
            }
        };
        private readonly StackPanel _npLyricsLines = new()
        {
            VerticalAlignment = VerticalAlignment.Top,
            RenderTransform = new TranslateTransform()
        };
        private static readonly TimeSpan LyricsSlide = TimeSpan.FromMilliseconds(450);
        private static readonly CubicEaseOut LyricsSlideEasing = new();
        private double _npLyricsSlideFrom;
        private DateTime _npLyricsSlideStart = DateTime.MinValue;
        private readonly ScrollViewer _npLyricsPlain = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, IsVisible = false };
        private readonly TextBlock _npLyricsNote = new()
        {
            FontSize = 14, FontStyle = FontStyle.Italic, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16),
            Foreground = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255))
        };
        private readonly TextBlock _npLyricsPlainText = new()
        {
            FontSize = 22, LineHeight = 36, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromArgb(215, 255, 255, 255))
        };
        private readonly TextBlock _npLyricsMessage = new()
        {
            FontSize = 20, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Center, IsVisible = false
        };
        private readonly Slider _npLyricsDelaySlider = new()
        {
            Orientation = Orientation.Vertical, Minimum = -LyricsDelayLimitMs / 1000.0, Maximum = LyricsDelayLimitMs / 1000.0, Height = 110,
            TickFrequency = 0.1, IsSnapToTickEnabled = true, HorizontalAlignment = HorizontalAlignment.Center
        };
        private readonly TextBlock _npLyricsDelayValue = new()
        {
            FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, MinWidth = 44, TextAlignment = TextAlignment.Center
        };
        private readonly Flyout _npLyricsDelayFlyout = new() { Placement = PlacementMode.Bottom };
        private readonly DispatcherTimer _npLyricsTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
        private IReadOnlyList<LyricLine> _npLyricLines = [];
        private readonly List<Run[]?> _npLyricWordRuns = [];
        private double[] _npWordFill = [];
        private int _npLyricIndex = -1;
        private string _npLyricsKey = string.Empty;
        private DeviceStatus? _npLyricsStatus;
        private CancellationTokenSource? _npLyricsCancel;

        private Control BuildLyricsPanel()
        {
            _npLyricsButton.Classes.Add("pill");
            _npLyricsButton.Click += (_, _) =>
            {
                _owner.NowPlayingLyrics = !_owner.NowPlayingLyrics;
                ApplyLyricsVisibility();
            };
            BuildLyricsDelayFlyout();
            _npLyricsSynced.Children.Add(_npLyricsLines);
            _npLyricsPlain.Content = new StackPanel { Children = { _npLyricsNote, _npLyricsPlainText } };
            _npLyricsPanel.Child = new Panel { Children = { _npLyricsSynced, _npLyricsPlain, _npLyricsMessage } };
            _npLyricsTimer.Tick += (_, _) => StepLyrics();
            _npLyricsSynced.SizeChanged += (_, _) => ScrollLyrics();
            _npOverlay.SizeChanged += (_, _) => LayoutLyrics();
            return _npLyricsPanel;
        }

        private void BuildLyricsDelayFlyout()
        {
            ToolTip.SetTip(_npLyricsDelaySlider, "Up shows the lyrics later, down shows them earlier");
            _npLyricsDelayFlyout.Content = ScaledPopup(new StackPanel
            {
                Spacing = 2, Margin = new Thickness(0, 2),
                Children =
                {
                    new TextBlock { Text = LyricsDelayText(LyricsDelayLimitMs), Classes = { "dim", "small" }, HorizontalAlignment = HorizontalAlignment.Center },
                    _npLyricsDelaySlider,
                    new TextBlock { Text = LyricsDelayText(-LyricsDelayLimitMs), Classes = { "dim", "small" }, HorizontalAlignment = HorizontalAlignment.Center },
                    _npLyricsDelayValue
                }
            });
            _npLyricsDelaySlider.PropertyChanged += (_, e) =>
            {
                if (e.Property != RangeBase.ValueProperty) return;
                int delayMs = (int)Math.Round(_npLyricsDelaySlider.Value * 1000);
                _npLyricsDelayValue.Text = LyricsDelayText(delayMs);
                _owner.SetLyricsDelay(delayMs, save: false);
                StepLyrics();
            };
            _npLyricsDelayFlyout.Opening += (_, _) =>
            {
                _npLyricsDelaySlider.Value = _owner.LyricsDelayMs / 1000.0;
                _npLyricsDelayValue.Text = LyricsDelayText(_owner.LyricsDelayMs);
            };
            _npLyricsDelayFlyout.Closed += (_, _) =>
            {
                _owner.SetLyricsDelay(_owner.LyricsDelayMs, save: true);
                WakeNowPlaying();
            };
            _npLyricsDelayButton.Classes.Add("pill");
            _npLyricsDelayButton.Flyout = _npLyricsDelayFlyout;
        }

        private static string LyricsDelayText(int delayMs) =>
            delayMs == 0 ? "0 s" : (delayMs / 1000.0).ToString("+0.0 s;−0.0 s", System.Globalization.CultureInfo.CurrentCulture);

        private bool LyricsOnly => NpStyle == NowPlayingStyle.Lyrics;

        private bool LyricsAllowed => !IsSplit(NpStyle);

        private bool LyricsShown => (_owner.NowPlayingLyrics && LyricsAllowed) || LyricsOnly;

        private void ApplyLyricsVisibility()
        {
            bool only = LyricsOnly, on = LyricsShown;
            _npLyricsButton.IsVisible = !only && LyricsAllowed;
            _npLyricsDelayButton.IsVisible = on;
            if (_npLyricsDelayFlyout.IsOpen && !on) _npLyricsDelayFlyout.Hide();
            _npLyricsButton.Content = _owner.NowPlayingLyrics ? "Hide lyrics" : "Lyrics";
            ToolTip.SetTip(_npLyricsButton, _owner.NowPlayingLyrics
                ? "Hide the lyrics"
                : "Show lyrics that scroll with the song. The title and artist are sent to LRCLIB (lrclib.net) to find them.");
            _npLyricsPanel.IsVisible = on;
            _npLyricsPanel.HorizontalAlignment = only ? HorizontalAlignment.Center : HorizontalAlignment.Right;
            _npLyricsPanel.Background = only ? Brushes.Transparent : LyricsPanelBackground;
            var alignment = only ? TextAlignment.Center : TextAlignment.Left;
            foreach (var line in _npLyricsLines.Children.OfType<TextBlock>()) StyleLyricLine(line);
            _npLyricsPlainText.FontSize = only ? 30 : 22;
            _npLyricsPlainText.LineHeight = only ? 48 : 36;
            _npLyricsMessage.FontSize = only ? 26 : 20;
            _npLyricsPlainText.TextAlignment = _npLyricsNote.TextAlignment = _npLyricsMessage.TextAlignment = alignment;
            ApplyQueueState();
            LayoutLyrics();
            Dispatcher.UIThread.Post(ScrollLyrics, DispatcherPriority.Background);
            if (!on) ClearLyrics();
            else if (_npLyricsStatus != null) LoadLyrics(_npLyricsStatus);
        }

        private void LayoutLyrics()
        {
            bool only = LyricsOnly, beside = (_npLyricsPanel.IsVisible && !only) || _npQueuePanel.IsVisible;
            double width = only ? Math.Clamp(_npOverlay.Bounds.Width * 0.7, 360, 1100) : Math.Clamp(_npOverlay.Bounds.Width * 0.36, 300, 640);
            double room = beside ? width + 32 : 0;
            if (NowPlayingSettingsOpen) room = Math.Max(room, SettingsPanelWidth + 16);
            _npSideRoom = room;
            ApplyStageMargin();
            double side = room > 0 && !IsSplit(NpStyle) ? LyricsGroupSide(room - 32) : 0;
            _npLyricsPanel.Width = width;
            _npLyricsPanel.Margin = only ? new Thickness(0, 76, 0, 40) : new Thickness(0, 76, 32 + side, 40);
            _npQueuePanel.Width = width;
            _npQueuePanel.Margin = new Thickness(0, 76, 32 + side, 40);
            _npStageBox.Margin = new Thickness(side, StageTopRoom, room > 0 ? room + side : 0, 0);
            _npAmbient.Margin = new Thickness(side, 0, room > 0 ? room + 8 + side : 0, 0);
            LayoutSplitText(room);
        }

        private double LyricsGroupSide(double panelWidth)
        {
            bool ambient = IsAmbient(NpStyle);
            double contentWidth = ambient ? 1280 : _npStage.Width + ShadowRoom.Left + ShadowRoom.Right;
            double contentHeight = ambient ? 900 : _npStage.Height + ShadowRoom.Top + ShadowRoom.Bottom;
            if (!ambient && _npStageBox.Child is { DesiredSize: { Width: > 0, Height: > 0 } size}) (contentWidth, contentHeight) = (size.Width, size.Height);
            double areaWidth = _npOverlay.Bounds.Width - panelWidth - (ambient ? 120 : 32);
            double areaHeight = _npOverlay.Bounds.Height - NpPlayerBarHeight - (ambient ? 88 : StageTopRoom);
            if (areaWidth <= 0 || areaHeight <= 0 || double.IsNaN(contentWidth) || double.IsNaN(contentHeight)) return 0;
            double scale = Math.Min(areaWidth / contentWidth, areaHeight / contentHeight);
            return Math.Max(0, (areaWidth - contentWidth * scale) / 2);
        }

        private void UpdateLyricsTrack(DeviceStatus status)
        {
            _npLyricsStatus = status;
            if (LyricsShown && _npOverlay.IsVisible) LoadLyrics(status);
        }

        private void LoadLyrics(DeviceStatus status)
        {
            string key = $"{status.Title}\n{status.Artist}";
            if (key == _npLyricsKey) return;
            ClearLyrics();
            _npLyricsKey = key;
            if (status.Title.Trim().Length == 0)
            {
                ShowLyricsMessage("There's no song title to look up lyrics for.");
                return;
            }
            ShowLyricsMessage("Looking for lyrics…");
            var cancel = _npLyricsCancel = new CancellationTokenSource();
            _ = FetchLyricsAsync(status, key, cancel.Token);
        }

        private async Task FetchLyricsAsync(DeviceStatus status, string key, CancellationToken cancel)
        {
            for (int attempt = 0; ; attempt++)
            {
                Lyrics? lyrics;
                try
                {
                    lyrics = await _owner.GetLyricsAsync(status.Title.Trim(), status.Artist.Trim(), status.Album.Trim(), status.DurationMs / 1000, cancel);
                }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception e)
                {
                    if (key != _npLyricsKey) return;
                    string problem = e is LyricsServiceException { Busy: true } ? "The lyrics service is busy" : "Couldn't reach the lyrics service";
                    if (attempt >= LyricsAutoRetries)
                    {
                        ShowLyricsMessage($"{problem}. Hide and show the lyrics to try again.");
                        return;
                    }
                    ShowLyricsMessage($"{problem}, trying again shortly…");
                    try
                    {
                        await Task.Delay(LyricsRetryDelay, cancel);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    ShowLyricsMessage("Looking for lyrics…");
                    continue;
                }
                if (cancel.IsCancellationRequested || key != _npLyricsKey) return;
                ShowLyrics(lyrics);
                return;
            }
        }

        private void ShowLyricsMessage(string message)
        {
            _npLyricsMessage.Text = message;
            _npLyricsMessage.IsVisible = true;
        }

        private void ShowLyrics(Lyrics? lyrics)
        {
            if (lyrics == null)
            {
                ShowLyricsMessage("No lyrics found for this song.");
                return;
            }
            if (lyrics.Synced.Count == 0 && lyrics.Plain.Length == 0)
            {
                ShowLyricsMessage("This song is instrumental.");
                return;
            }
            _npLyricsMessage.IsVisible = false;
            bool timed = _npIp != null && _positions.ContainsKey(_npIp);
            if (lyrics.Synced.Count > 0 && timed)
            {
                _npLyricLines = lyrics.Synced;
                foreach (var line in lyrics.Synced) _npLyricsLines.Children.Add(LyricText(line));
                _npLyricsSynced.IsVisible = true;
                _npLyricIndex = -1;
                _npLyricsTimer.Interval = lyrics.WordSynced ? WordLyricsTick : LineLyricsTick;
                _npLyricsTimer.Start();
                StepLyrics();
                Dispatcher.UIThread.Post(ScrollLyrics, DispatcherPriority.Background);
                return;
            }
            _npLyricsNote.Text = lyrics.Synced.Count == 0
                ? "These lyrics have no timing, so they can't scroll along with the song."
                : "This source doesn't report how far into the song it is, so the lyrics can't scroll along with it.";
            _npLyricsPlainText.Text = lyrics.Plain.Length > 0 ? lyrics.Plain : string.Join('\n', lyrics.Synced.Select(l => l.Text));
            _npLyricsPlain.Offset = default;
            _npLyricsPlain.IsVisible = true;
        }

        private TextBlock LyricText(LyricLine line)
        {
            var text = Loc.Keep(new TextBlock
            {
                FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = LyricDim, Cursor = new Cursor(StandardCursorType.Hand)
            });
            if (line.Words is { Count: > 0 } words)
            {
                var runs = words.Select(word => new Run(word.Text)).ToArray();
                text.Inlines = [.. runs];
                _npLyricWordRuns.Add(runs);
            }
            else
            {
                text.Text = line.Text.Length > 0 ? line.Text : "…";
                _npLyricWordRuns.Add(null);
            }
            StyleLyricLine(text);
            ToolTip.SetTip(text, "Play from here");
            text.PointerPressed += async (_, e) =>
            {
                if (_npIp is not { } ip || _npControls?.Previous.IsEnabled != true) return;
                e.Handled = true;
                await SeekAsync(ip, line.TimeMs / 1000);
            };
            return text;
        }

        private void StyleLyricLine(TextBlock line)
        {
            bool only = LyricsOnly;
            line.FontSize = only ? 44 : 28;
            line.Margin = new Thickness(0, 0, 0, only ? 26 : 18);
            line.TextAlignment = only ? TextAlignment.Center : TextAlignment.Left;
        }

        private void StepLyrics()
        {
            if (_npIp is not { } ip || _npLyricLines.Count == 0 || !_positions.TryGetValue(ip, out var p)) return;
            int ms = p.PositionMs + (p.Playing ? (int)(DateTime.UtcNow - p.Fetched).TotalMilliseconds : 0) - _owner.LyricsDelayMs;
            int index = -1;
            for (int i = 0; i < _npLyricLines.Count && _npLyricLines[i].TimeMs <= ms + LyricsLeadMs; i++) index = i;
            if (index != _npLyricIndex)
            {
                if (_npLyricIndex >= 0 && _npLyricIndex < _npLyricsLines.Children.Count)
                {
                    ((TextBlock)_npLyricsLines.Children[_npLyricIndex]).Foreground = LyricDim;
                    if (WordRuns(_npLyricIndex) is { } previous)
                        foreach (var run in previous) run.ClearValue(TextElement.ForegroundProperty);
                }
                _npLyricIndex = index;
                if (index >= 0)
                {
                    var runs = WordRuns(index);
                    ((TextBlock)_npLyricsLines.Children[index]).Foreground = runs == null ? Brushes.White : LyricDim;
                    _npWordFill = new double[runs?.Length ?? 0];
                    Array.Fill(_npWordFill, -1);
                }
                ScrollLyrics();
            }
            if (index >= 0) FillLyricWords(index, ms);
        }

        private Run[]? WordRuns(int index) => index >= 0 && index < _npLyricWordRuns.Count ? _npLyricWordRuns[index] : null;

        private void FillLyricWords(int index, int ms)
        {
            if (WordRuns(index) is not { } runs || _npLyricLines[index].Words is not { } words || runs.Length != _npWordFill.Length) return;
            var line = _npLyricLines[index];
            for (int i = 0; i < runs.Length; i++)
            {
                int start = words[i].TimeMs;
                int end = i + 1 < words.Count ? words[i + 1].TimeMs : line.EndMs > start ? line.EndMs : start + LastWordMs;
                double fill = ms <= start ? 0 : ms >= end ? 1 : (ms - start) / (double)(end - start);
                fill = Math.Round(fill, 2);
                if (fill == _npWordFill[i]) continue;
                _npWordFill[i] = fill;
                if (fill <= 0) runs[i].ClearValue(TextElement.ForegroundProperty);
                else if (fill >= 1) runs[i].Foreground = Brushes.White;
                else runs[i].Foreground = WordFillBrush(fill);
            }
        }

        private static LinearGradientBrush WordFillBrush(double fill)
        {
            double edge = fill * (1 + WordEdge * 2) - WordEdge;
            return new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Colors.White, Math.Clamp(edge - WordEdge, 0, 1)),
                    new GradientStop(((ISolidColorBrush)LyricDim).Color, Math.Clamp(edge + WordEdge, 0, 1))
                }
            };
        }

        private void ScrollLyrics()
        {
            if (_npLyricsLines.RenderTransform is not TranslateTransform shift) return;
            double anchor = _npLyricsSynced.Bounds.Height * 0.38;
            double target = _npLyricIndex >= 0 && _npLyricIndex < _npLyricsLines.Children.Count
                ? anchor - (_npLyricsLines.Children[_npLyricIndex].Bounds.Y + _npLyricsLines.Children[_npLyricIndex].Bounds.Height / 2)
                : anchor - 20;
            if (Math.Abs(target - shift.Y) < 0.5) return;
            double progress = Math.Clamp((DateTime.UtcNow - _npLyricsSlideStart) / LyricsSlide, 0, 1);
            double shown = shift.Y + _npLyricsSlideFrom * (1 - LyricsSlideEasing.Ease(progress));
            shift.Y = target;
            if (ElementComposition.GetElementVisual(_npLyricsLines) is not { } visual || !_npLyricsLines.IsEffectivelyVisible)
            {
                _npLyricsSlideFrom = 0;
                return;
            }
            _npLyricsSlideFrom = shown - target;
            _npLyricsSlideStart = DateTime.UtcNow;
            visual.StopAnimation("Translation");
            var slide = visual.Compositor.CreateVector3DKeyFrameAnimation();
            slide.InsertKeyFrame(0, new Vector3D(0, _npLyricsSlideFrom, 0), new LinearEasing());
            slide.InsertKeyFrame(1, default, LyricsSlideEasing);
            slide.Duration = LyricsSlide;
            visual.StartAnimation("Translation", slide);
        }

        private void ClearLyrics()
        {
            _npLyricsCancel?.Cancel();
            _npLyricsCancel = null;
            _npLyricsTimer.Stop();
            _npLyricsKey = string.Empty;
            _npLyricLines = [];
            _npLyricWordRuns.Clear();
            _npWordFill = [];
            _npLyricIndex = -1;
            _npLyricsLines.Children.Clear();
            _npLyricsPlainText.Text = string.Empty;
            _npLyricsSynced.IsVisible = _npLyricsPlain.IsVisible = _npLyricsMessage.IsVisible = false;
        }
    }
}
