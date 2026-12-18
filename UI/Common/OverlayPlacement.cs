using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace WiimControl;

static class OverlayPlacement
{
    private static readonly TimeSpan FollowInterval = TimeSpan.FromMilliseconds(80);

    public static PixelRect FreeArea(Screen screen)
    {
#if WINDOWS
        return AutoHideTaskbar.Trim(screen.WorkingArea, screen.Bounds);
#else
        return screen.WorkingArea;
#endif
    }

    public static void FollowTaskbar(Window window, Action reposition)
    {
#if WINDOWS
        var timer = new DispatcherTimer { Interval = FollowInterval };
        timer.Tick += (_, _) =>
        {
            if (AutoHideTaskbar.IsOn) reposition();
        };
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property != Visual.IsVisibleProperty) return;
            if (window.IsVisible) timer.Start();
            else timer.Stop();
        };
        window.Closed += (_, _) => timer.Stop();
#endif
    }
}
