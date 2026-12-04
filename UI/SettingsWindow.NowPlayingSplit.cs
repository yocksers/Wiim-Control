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
        private static readonly Thickness SplitTextMargin = new(60, 90, 60, 60);

        private readonly Grid _npSplit = new() { ColumnDefinitions = new ColumnDefinitions("*,*"), IsVisible = false };
        private readonly Border _npSplitControls = new() { Width = SplitColumnWidth };
        private readonly FlipClock _npSplitClock = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 56) };
        private readonly Viewbox _npSplitRight = new()
        {
            Stretch = Stretch.Uniform, Margin = SplitTextMargin, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };

        private static bool IsSplit(NowPlayingStyle style) => style == NowPlayingStyle.Split;

        private void BuildSplit()
        {
            var art = new Rectangle { Fill = Palette.Input };
            var old = new Rectangle { Opacity = 0, IsHitTestVisible = false };
            _npArtShapes.Add((art, old));
            _npSplit.Children.Add(new Panel { ClipToBounds = true, Children = { art, old } });
            _npSplitRight.Child = new StackPanel { Width = SplitColumnWidth, Children = { _npSplitClock, _npSplitControls } };
            ApplySplitClock();
            Grid.SetColumn(_npSplitRight, 1);
            _npSplit.Children.Add(_npSplitRight);
        }

        private void ApplySplitClock()
        {
            _npSplitClock.IsVisible = _owner.NowPlayingSplitClock;
            _npSplitClock.Running = _npOverlay.IsVisible && IsSplit(NpStyle) && _owner.NowPlayingSplitClock;
        }

        private Task SetSplitClock(bool shown)
        {
            _owner.NowPlayingSplitClock = shown;
            ApplySplitClock();
            return Task.CompletedTask;
        }

        private void LayoutSplitText(double lyricsWidth) =>
            _npSplitRight.Margin = SplitTextMargin + new Thickness(0, 0, lyricsWidth, 0);
    }
}
