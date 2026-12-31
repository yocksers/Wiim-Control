using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;

namespace WiimControl;

sealed class PictureRenewal : Control
{
    private int _wanted;
    private static int _done;

    public PictureRenewal()
    {
        IsHitTestVisible = false;
        Focusable = false;
    }

    internal static int Done => Volatile.Read(ref _done);

    public void Renew()
    {
        _wanted++;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context) => context.Custom(new Release(new Rect(Bounds.Size), _wanted));

    private sealed class Release(Rect bounds, int wanted) : ICustomDrawOperation
    {
        private int _pending = wanted > 0 ? 1 : 0;
        private readonly int _wanted = wanted;

        public Rect Bounds => bounds;

        public bool HitTest(Point p) => false;

        public bool Equals(ICustomDrawOperation? other) => other is Release release && release._wanted == _wanted && release.Bounds == Bounds;

        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            if (Interlocked.Exchange(ref _pending, 0) == 0 || context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            if (lease.GrContext is not { } gpu) return;
            gpu.Flush(submit: true, synchronous: true);
            gpu.PurgeUnlockedResources(scratchResourcesOnly: false);
            Interlocked.Increment(ref _done);
        }
    }
}
