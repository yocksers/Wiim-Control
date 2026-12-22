using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed class GpuIndicator : StackPanel
{
    private static readonly IBrush GpuBrush = new SolidColorBrush(Color.Parse("#4CC38A"));
    private static readonly IBrush CpuBrush = new SolidColorBrush(Color.Parse("#E8A33D"));

    private readonly Ellipse _dot = new() { Width = 8, Height = 8, Fill = Palette.TextDim, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _text = new() { Text = "…", FontSize = 12, Foreground = Palette.TextMuted, VerticalAlignment = VerticalAlignment.Center };

    public GpuIndicator()
    {
        Orientation = Orientation.Horizontal;
        Spacing = 6;
        VerticalAlignment = VerticalAlignment.Center;
        Background = Brushes.Transparent;
        Children.Add(new RenderProbe());
        Children.Add(_dot);
        Children.Add(_text);
        Show();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        RenderInfo.Changed += Show;
        Show();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        RenderInfo.Changed -= Show;
        base.OnDetachedFromVisualTree(e);
    }

    private void Show()
    {
        if (RenderInfo.Gpu is not { } gpu) return;
        _dot.Fill = gpu ? GpuBrush : CpuBrush;
        _text.Text = gpu ? "GPU" : "CPU";
        ToolTip.SetTip(this, gpu
            ? Loc.F("Animations are drawn by the graphics card ({0}).", RenderInfo.Backend)
            : Loc.T("Animations are drawn by the processor instead of the graphics card, so moving styles like the spinning CD can stutter. " +
                    "This happens over Remote Desktop, in virtual machines and with some graphics drivers."));
    }
}
