#if WINDOWS
using System.Runtime.InteropServices;
using Avalonia;

namespace WiimControl;

static class AutoHideTaskbar
{
    private const uint GetState = 4;
    private const uint GetTaskbarPos = 5;
    private const uint AutoHide = 1;
    private const uint EdgeLeft = 0, EdgeTop = 1, EdgeRight = 2, EdgeBottom = 3;
    private const int HiddenSliver = 6;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public int Size;
        public IntPtr Window;
        public uint CallbackMessage;
        public uint Edge;
        public Rect Bounds;
        public IntPtr Param;
    }

    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? windowName);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out Rect rect);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    public static bool IsOn
    {
        get
        {
            var data = new AppBarData { Size = Marshal.SizeOf<AppBarData>() };
            return ((uint)SHAppBarMessage(GetState, ref data) & AutoHide) != 0;
        }
    }

    public static PixelRect Trim(PixelRect area, PixelRect screen)
    {
        if (!IsOn) return area;
        var data = new AppBarData { Size = Marshal.SizeOf<AppBarData>() };
        if (SHAppBarMessage(GetTaskbarPos, ref data) == UIntPtr.Zero) return area;
        var tray = FindWindow("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero || !IsWindowVisible(tray) || !GetWindowRect(tray, out var bar)) return area;
        int left = Math.Max(bar.Left, screen.X), top = Math.Max(bar.Top, screen.Y);
        int right = Math.Min(bar.Right, screen.Right), bottom = Math.Min(bar.Bottom, screen.Bottom);
        if (right <= left || bottom <= top) return area;
        if ((data.Edge is EdgeTop or EdgeBottom ? bottom - top : right - left) <= HiddenSliver) return area;
        return data.Edge switch
        {
            EdgeBottom => new PixelRect(area.X, area.Y, area.Width, Math.Max(0, Math.Min(area.Bottom, top) - area.Y)),
            EdgeTop when bottom > area.Y => new PixelRect(area.X, bottom, area.Width, Math.Max(0, area.Bottom - bottom)),
            EdgeLeft when right > area.X => new PixelRect(right, area.Y, Math.Max(0, area.Right - right), area.Height),
            EdgeRight => new PixelRect(area.X, area.Y, Math.Max(0, Math.Min(area.Right, left) - area.X), area.Height),
            _ => area
        };
    }
}
#endif
