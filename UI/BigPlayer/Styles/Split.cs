using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double SplitColumnWidth = 600;
        private static readonly Thickness SplitTextMargin = new(60, 90, 60, 30);
        private static readonly Thickness SplitControlsMargin = new(60, 0, 60, 40);

        private readonly Grid _npSplit = new() { ColumnDefinitions = new ColumnDefinitions("*,*"), IsVisible = false };
        private readonly StackPanel _npSplitText = new() { Width = SplitColumnWidth };
        private readonly StackPanel _npSplitRows = new() { Width = SplitColumnWidth };
        private readonly FlipClock _npSplitClock = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 56) };
        private readonly Viewbox _npSplitRight = new()
        {
            Stretch = Stretch.Uniform, Margin = SplitTextMargin, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        private readonly Viewbox _npSplitBottom = new()
        {
            Stretch = Stretch.Uniform, Margin = SplitControlsMargin, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom
        };

        private readonly Rotate3DTransform _npSplitFlip = new() { Depth = 2600 };
        private readonly AnalogClock _npSplitAnalog = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 48) };
        private Rectangle? _npSplitArt;
        private Rectangle? _npSplitOld;

        private const double SplitMinScale = 0.35, SplitMaxScale = 1.8, SplitGap = 24;

        private static bool IsSplit(NowPlayingStyle style) => style == NowPlayingStyle.Split;

        private void ScaleSplitColumn(Grid right)
        {
            if (!right.IsEffectivelyVisible || _npSplitRight.Child is not Control top) return;
            double topHeight = top.DesiredSize.Height, bottomHeight = _npSplitRows.DesiredSize.Height;
            double width = right.Bounds.Width - _npSplitRight.Margin.Left - _npSplitRight.Margin.Right;
            double height = right.Bounds.Height - SplitTextMargin.Top - SplitTextMargin.Bottom - SplitControlsMargin.Bottom - SplitGap;
            if (topHeight + bottomHeight <= 0 || width <= 0 || height <= 0) return;
            double fit = Math.Min(width / SplitColumnWidth, height / (topHeight + bottomHeight));
            double scale = Math.Clamp(fit, SplitMinScale, SplitMaxScale);
            Resize(_npSplitRight, SplitColumnWidth * scale, topHeight * scale);
            Resize(_npSplitBottom, SplitColumnWidth * scale, bottomHeight * scale);
        }

        private static void Resize(Viewbox box, double width, double height)
        {
            if (double.IsNaN(box.Width) || Math.Abs(box.Width - width) > 0.5) box.Width = width;
            if (double.IsNaN(box.Height) || Math.Abs(box.Height - height) > 0.5) box.Height = height;
        }

        private void BuildSplit()
        {
            var art = new Rectangle { Fill = Palette.Input };
            var old = new Rectangle { Opacity = 0, IsHitTestVisible = false };
            _npArtShapes.Add((art, old));
            _npSplitArt = art;
            _npSplitOld = old;
            _npSplit.Children.Add(new Panel { ClipToBounds = true, Children = { new Panel { RenderTransform = _npSplitFlip, Children = { art, old } } } });
            _npSplitRight.Child = new StackPanel { Width = SplitColumnWidth, Children = { _npSplitClock, _npSplitAnalog, _npSplitText, AlbumDetailsBox() } };
            _npSplitBottom.Child = _npSplitRows;
            ApplySplitClock();
            var right = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Children = { _npSplitRight, _npSplitBottom } };
            right.LayoutUpdated += (_, _) => ScaleSplitColumn(right);
            Grid.SetRow(_npSplitBottom, 1);
            Grid.SetColumn(right, 1);
            _npSplit.Children.Add(right);
        }

        private void ApplySplitClock()
        {
            bool shown = _owner.NowPlayingSplitClock, analog = _owner.NowPlayingAnalogClock;
            _npSplitClock.HourMode = _owner.NowPlayingClockHours;
            bool running = _npOverlay.IsVisible && IsSplit(NpStyle) && shown;
            _npSplitClock.IsVisible = shown && !analog;
            _npSplitAnalog.IsVisible = shown && analog;
            _npSplitClock.Running = running && !analog;
            _npSplitAnalog.Running = running && analog;
            RefreshAlbumDetails();
        }

        private Task SetClockHours(int hours)
        {
            _owner.NowPlayingClockHours = hours;
            _npSplitClock.HourMode = _owner.NowPlayingClockHours;
            UpdateCornerClock();
            ShowGlanceClock();
            UpdateNixieClock();
            return Task.CompletedTask;
        }

        private Task SetSplitClockStyle(bool analog)
        {
            _owner.NowPlayingSplitClock = true;
            _owner.NowPlayingAnalogClock = analog;
            ApplySplitClock();
            return Task.CompletedTask;
        }

        private Task SetCoverFit(CoverFit fit)
        {
            _owner.NowPlayingCoverFit = fit;
            FitSplitArt();
            return Task.CompletedTask;
        }

        private void FitSplitArt()
        {
            var stretch = _owner.NowPlayingCoverFit switch
            {
                CoverFit.Whole => Stretch.Uniform,
                CoverFit.Stretch => Stretch.Fill,
                _ => Stretch.UniformToFill
            };
            foreach (var shape in new[] { _npSplitArt, _npSplitOld })
                if (shape?.Fill is ImageBrush brush && brush.Stretch != stretch)
                    shape.Fill = new ImageBrush(brush.Source) { Stretch = stretch };
        }

        private Task SetSplitClock(bool shown)
        {
            _owner.NowPlayingSplitClock = shown;
            ApplySplitClock();
            return Task.CompletedTask;
        }

        private void LayoutSplitText(double lyricsWidth)
        {
            _npSplitRight.Margin = SplitTextMargin + new Thickness(0, 0, lyricsWidth, 0);
            _npSplitBottom.Margin = SplitControlsMargin + new Thickness(0, 0, lyricsWidth, 0);
        }
    }
}
