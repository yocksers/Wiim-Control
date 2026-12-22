using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;

namespace WiimControl;

sealed class PlayingIndicator : Control
{
    private const int BarCount = 4;
    private const double Gap = 2;
    private const double LoopSeconds = 6;
    private const int Samples = 48;
    private static readonly double[] Speeds = [5.3, 7.9, 4.4, 6.7];
    private static readonly double[] Phases = [0, 1.9, 3.3, 4.8];
    private readonly Bar[] _bars;
    private IBrush _foreground = Palette.Text;
    private bool _attached;
    private bool _running;

    public IBrush Foreground
    {
        get => _foreground;
        set
        {
            _foreground = value;
            foreach (var bar in _bars) bar.InvalidateVisual();
        }
    }

    public PlayingIndicator()
    {
        Width = 14;
        Height = 12;
        IsVisible = false;
        _bars = Enumerable.Range(0, BarCount).Select(_ => new Bar(this)).ToArray();
        foreach (var bar in _bars) VisualChildren.Add(bar);
    }

    private static double Level(int bar, double t)
    {
        double wave = (Math.Sin(t * Speeds[bar] + Phases[bar]) + Math.Sin(t * Speeds[bar] * 0.61 + Phases[bar] * 1.7)) / 2;
        return 0.2 + 0.8 * Math.Abs(wave);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var bar in _bars) bar.Measure(availableSize);
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double barWidth = Math.Max(0, (finalSize.Width - Gap * (BarCount - 1)) / BarCount);
        for (int i = 0; i < BarCount; i++) _bars[i].Arrange(new Rect(i * (barWidth + Gap), 0, barWidth, finalSize.Height));
        if (_running) Restart();
        return finalSize;
    }

    private void Update()
    {
        bool run = _attached && IsVisible;
        if (run == _running) return;
        _running = run;
        if (run) Restart();
        else Stop();
    }

    private void Restart()
    {
        for (int i = 0; i < BarCount; i++)
        {
            if (ElementComposition.GetElementVisual(_bars[i]) is not { } visual) continue;
            visual.StopAnimation("Scale");
            visual.CenterPoint = new Vector3D(0, _bars[i].Bounds.Height, 0);
            var animation = visual.Compositor.CreateVector3DKeyFrameAnimation();
            for (int s = 0; s <= Samples; s++)
            {
                double t = s == Samples ? 0 : s * LoopSeconds / Samples;
                animation.InsertKeyFrame((float)s / Samples, new Vector3D(1, Level(i, t), 1), new LinearEasing());
            }
            animation.Duration = TimeSpan.FromSeconds(LoopSeconds);
            animation.IterationBehavior = AnimationIterationBehavior.Forever;
            visual.StartAnimation("Scale", animation);
        }
    }

    private void Stop()
    {
        foreach (var bar in _bars)
        {
            if (ElementComposition.GetElementVisual(bar) is not { } visual) continue;
            visual.StopAnimation("Scale");
            visual.Scale = new Vector3D(1, 1, 1);
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Update();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _attached = false;
        Update();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty) Update();
    }

    private sealed class Bar(PlayingIndicator owner) : Control
    {
        public override void Render(DrawingContext context) =>
            context.DrawRectangle(owner.Foreground, null, new Rect(Bounds.Size), 1, 1);
    }
}
