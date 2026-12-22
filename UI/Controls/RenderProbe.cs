using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;

namespace WiimControl;

static class RenderInfo
{
    public static bool? Gpu { get; private set; }
    public static string Backend { get; private set; } = string.Empty;
    public static bool OnCpu => Gpu == false;
    public static event Action? Changed;

    internal static void Report(bool gpu, string backend)
    {
        if (Gpu == gpu && Backend == backend) return;
        Gpu = gpu;
        Backend = backend;
        Changed?.Invoke();
    }
}

sealed class RenderProbe : Control
{
    public RenderProbe()
    {
        IsHitTestVisible = false;
        Focusable = false;
    }

    public override void Render(DrawingContext context) => context.Custom(new Check());

    protected override Size MeasureOverride(Size availableSize) => new(1, 1);

    private sealed class Check : ICustomDrawOperation
    {
        public Rect Bounds => new(0, 0, 1, 1);

        public bool HitTest(Point p) => false;

        public bool Equals(ICustomDrawOperation? other) => other is Check;

        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            bool gpu = lease.GrContext != null;
            string backend = lease.GrContext?.Backend.ToString() ?? string.Empty;
            if (RenderInfo.Gpu == gpu && RenderInfo.Backend == backend) return;
            Dispatcher.UIThread.Post(() => RenderInfo.Report(gpu, backend));
        }
    }
}
