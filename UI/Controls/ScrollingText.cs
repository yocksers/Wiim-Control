using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace WiimControl;

sealed class ScrollingText : TextBlock
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(2.5);
    private const double SpeedPerFontSize = 2.2;
    private const double GapPerFontSize = 3;

    private TimeSpan? _started;
    private double _offset;
    private bool _framePending;
    private const double FrameSlack = 0.004;
    private TimeSpan _lastFrame = TimeSpan.MinValue / 2;
    private static readonly HashSet<ScrollingText> Attached = [];
    private static readonly DispatcherTimer Watch = new(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
    {
        foreach (var text in Attached.ToList()) text.Animate();
    }) { IsEnabled = false };

    public ScrollingText()
    {
        TextWrapping = TextWrapping.NoWrap;
        TextTrimming = TextTrimming.None;
        ClipToBounds = true;
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    private double TextWidth => TextLayout.WidthIncludingTrailingWhitespace;

    private double Gap => Math.Max(24, FontSize * GapPerFontSize);

    private bool Overflows => IsEffectivelyVisible && Bounds.Width > 0 && TextWidth > Bounds.Width - Padding.Left - Padding.Right + 0.5;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty || change.Property == BoundsProperty || change.Property == IsVisibleProperty)
        {
            if (change.Property == TextProperty)
            {
                _started = null;
                _offset = 0;
            }
            Animate();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _started = null;
        _offset = 0;
        Attached.Add(this);
        if (!Watch.IsEnabled) Watch.Start();
        Animate();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Attached.Remove(this);
        if (Attached.Count == 0) Watch.Stop();
    }

    private void Animate()
    {
        if (_framePending || !Overflows)
        {
            if (!Overflows && _offset != 0)
            {
                _offset = 0;
                InvalidateVisual();
            }
            return;
        }
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        _framePending = true;
        top.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan now)
    {
        _framePending = false;
        if (!Overflows)
        {
            _started = null;
            if (_offset != 0)
            {
                _offset = 0;
                InvalidateVisual();
            }
            return;
        }
        _started ??= now;
        double distance = TextWidth + Gap;
        double speed = Math.Max(30, FontSize * SpeedPerFontSize);
        double scroll = distance / speed;
        double cycle = Pause.TotalSeconds + scroll;
        double phase = (now - _started.Value).TotalSeconds % cycle;
        double offset = phase <= Pause.TotalSeconds ? 0 : (phase - Pause.TotalSeconds) * speed;
        if (Math.Abs(offset - _offset) > 0.01 && (offset == 0 || (now - _lastFrame).TotalSeconds >= FrameTimer.CappedFrame - FrameSlack))
        {
            _offset = offset;
            _lastFrame = now;
            InvalidateVisual();
        }
        Animate();
    }

    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        if (_offset == 0 && !Overflows)
        {
            base.RenderTextLayout(context, origin);
            return;
        }
        double start = TextLayout.TextLines.Count > 0 ? TextLayout.TextLines[0].Start : 0;
        double shift = -start - _offset;
        using (context.PushTransform(Matrix.CreateTranslation(shift, 0))) base.RenderTextLayout(context, origin);
        if (_offset > 0)
            using (context.PushTransform(Matrix.CreateTranslation(shift + TextWidth + Gap, 0))) base.RenderTextLayout(context, origin);
    }
}
