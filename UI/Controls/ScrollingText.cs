using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using Avalonia.Threading;

namespace WiimControl;

sealed class ScrollingText : TextBlock
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(2.5);
    private const double SpeedPerFontSize = 2.2;
    private const double GapPerFontSize = 3;
    private const string Slide = "Translation";

    private readonly Strip _strip;
    private bool _scrolling;
    private (double Distance, double Speed)? _running;
    private Point _origin;
    private static readonly HashSet<ScrollingText> Attached = [];
    private static readonly DispatcherTimer Watch = new(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
    {
        foreach (var text in Attached.ToList()) text.Update();
    }) { IsEnabled = false };

    public ScrollingText()
    {
        TextWrapping = TextWrapping.NoWrap;
        TextTrimming = TextTrimming.None;
        ClipToBounds = true;
        _strip = new Strip(this);
        VisualChildren.Add(_strip);
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    private double TextWidth => TextLayout.WidthIncludingTrailingWhitespace;

    private double Gap => Math.Max(24, FontSize * GapPerFontSize);

    private bool Overflows => IsEffectivelyVisible && Bounds.Width > 0 && TextWidth > Bounds.Width - Padding.Left - Padding.Right + 0.5;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty || change.Property == BoundsProperty || change.Property == IsVisibleProperty ||
            change.Property == FontSizeProperty || change.Property == PaddingProperty)
            Dispatcher.UIThread.Post(() => Update(restart: change.Property == TextProperty), DispatcherPriority.Render);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Attached.Add(this);
        if (!Watch.IsEnabled) Watch.Start();
        Dispatcher.UIThread.Post(() => Update(restart: true), DispatcherPriority.Render);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Attached.Remove(this);
        if (Attached.Count == 0) Watch.Stop();
        StopScroll();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = base.MeasureOverride(availableSize);
        _strip.Measure(availableSize);
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        _strip.Arrange(new Rect(finalSize));
        return size;
    }

    private void Update(bool restart = false)
    {
        bool scroll = Overflows;
        if (scroll != _scrolling)
        {
            _scrolling = scroll;
            restart = true;
            InvalidateVisual();
            _strip.InvalidateVisual();
        }
        if (!scroll)
        {
            StopScroll();
            return;
        }
        double distance = TextWidth + Gap, speed = Math.Max(30, FontSize * SpeedPerFontSize);
        if (!restart && _running is { } running && Math.Abs(running.Distance - distance) < 0.5 && Math.Abs(running.Speed - speed) < 0.01) return;
        if (restart) _strip.InvalidateVisual();
        StartScroll(distance, speed);
    }

    private void StartScroll(double distance, double speed)
    {
        if (ElementComposition.GetElementVisual(_strip) is not { } visual)
        {
            _running = null;
            return;
        }
        visual.StopAnimation(Slide);
        visual.Translation = default;
        double cycle = Pause.TotalSeconds + distance / speed;
        var animation = visual.Compositor.CreateVector3DKeyFrameAnimation();
        animation.InsertKeyFrame(0, default, new LinearEasing());
        animation.InsertKeyFrame((float)(Pause.TotalSeconds / cycle), default, new LinearEasing());
        animation.InsertKeyFrame(1, new Vector3D(-distance, 0, 0), new LinearEasing());
        animation.Duration = TimeSpan.FromSeconds(cycle);
        animation.IterationBehavior = AnimationIterationBehavior.Forever;
        visual.StartAnimation(Slide, animation);
        _running = (distance, speed);
    }

    private void StopScroll()
    {
        if (_running == null) return;
        _running = null;
        if (ElementComposition.GetElementVisual(_strip) is not { } visual) return;
        visual.StopAnimation(Slide);
        visual.Translation = default;
    }

    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        if (origin != _origin)
        {
            _origin = origin;
            if (_scrolling) Dispatcher.UIThread.Post(_strip.InvalidateVisual);
        }
        if (!_scrolling) base.RenderTextLayout(context, origin);
    }

    private sealed class Strip(ScrollingText owner) : Control
    {
        public override void Render(DrawingContext context)
        {
            if (!owner._scrolling) return;
            var layout = owner.TextLayout;
            double start = layout.TextLines.Count > 0 ? layout.TextLines[0].Start : 0;
            var origin = owner._origin == default ? new Point(owner.Padding.Left, owner.Padding.Top) : owner._origin;
            layout.Draw(context, new Point(origin.X - start, origin.Y));
            layout.Draw(context, new Point(origin.X - start + owner.TextWidth + owner.Gap, origin.Y));
        }
    }
}
