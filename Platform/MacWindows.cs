using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace WiimControl;

static class MacWindows
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    internal const ulong JoinsAllSpaces = 1 << 0, MovesToActiveSpace = 1 << 1, FullScreenPrimary = 1 << 7, FullScreenAuxiliary = 1 << 8, FullScreenNone = 1 << 9;
    private const ulong FullScreenStyle = 1 << 14;
    private const ulong OcclusionVisible = 1 << 1;
    private const long RegularApp = 0, AccessoryApp = 1;
    private static readonly TimeSpan SpaceSwitch = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan PolicyChange = TimeSpan.FromMilliseconds(100);
    private static readonly Dictionary<Window, ulong> Lifted = [];
    private static readonly HashSet<Window> Waiting = [];

    [DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
    [DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern ulong SendFlags(IntPtr receiver, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void SendFlags(IntPtr receiver, IntPtr selector, ulong flags);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SendTest(IntPtr receiver, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SendPolicy(IntPtr receiver, IntPtr selector, long policy);

    internal static ulong OverFullScreen(ulong behavior) =>
        (behavior & ~(JoinsAllSpaces | FullScreenPrimary | FullScreenNone)) | MovesToActiveSpace | FullScreenAuxiliary;

    internal static void BringToFront(Window window)
    {
        if (OperatingSystem.IsMacOS()) _ = BringToFrontAsync(window);
    }

    internal static void Restore(Window window)
    {
        if (!OperatingSystem.IsMacOS() || !Lifted.Remove(window, out ulong behavior)) return;
        window.PropertyChanged -= OnWindowChanged;
        window.Closed -= OnWindowClosed;
        try
        {
            if (Native(window) is var native && native != IntPtr.Zero) SendFlags(native, sel_registerName("setCollectionBehavior:"), behavior);
            UpdateAppKind();
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Mac window", ex);
        }
    }

    [SupportedOSPlatform("macos")]
    private static async Task BringToFrontAsync(Window window)
    {
        if (!Waiting.Add(window)) return;
        try
        {
            OrderFront(window);
            await Task.Delay(SpaceSwitch);
            if (!NeedsLift(window)) return;
            Lift(window);
            await Task.Delay(PolicyChange);
            if (!Lifted.ContainsKey(window)) return;
            window.Activate();
            OrderFront(window);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Mac window", ex);
        }
        finally
        {
            Waiting.Remove(window);
        }
    }

    private static bool NeedsLift(Window window)
    {
        if (!window.IsVisible || window.WindowState is WindowState.Minimized or WindowState.FullScreen) return false;
        var native = Native(window);
        return native != IntPtr.Zero && (SendFlags(native, sel_registerName("styleMask")) & FullScreenStyle) == 0 &&
               !SendTest(native, sel_registerName("isOnActiveSpace"));
    }

    private static void Lift(Window window)
    {
        var native = Native(window);
        ulong behavior = SendFlags(native, sel_registerName("collectionBehavior"));
        if (Lifted.TryAdd(window, behavior))
        {
            window.PropertyChanged += OnWindowChanged;
            window.Closed += OnWindowClosed;
        }
        UpdateAppKind();
        SendFlags(native, sel_registerName("setCollectionBehavior:"), OverFullScreen(behavior));
    }

    private static void OrderFront(Window window)
    {
        var native = Native(window);
        if (!window.IsVisible || native == IntPtr.Zero) return;
        Send(native, sel_registerName("orderFrontRegardless"));
        Send(native, sel_registerName("makeKeyWindow"));
    }

    private static IntPtr App => Send(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));

    internal static bool IsRegularApp => Send(App, sel_registerName("activationPolicy")) == (IntPtr)RegularApp;

    internal static bool IsAppInFront => SendTest(App, sel_registerName("isActive"));

    internal static bool IsOnActiveSpace(Window window) =>
        Native(window) is var native && native != IntPtr.Zero && SendTest(native, sel_registerName("isOnActiveSpace"));

    internal static bool IsSeen(Window window) =>
        Native(window) is var native && native == IntPtr.Zero || (SendFlags(native, sel_registerName("occlusionState")) & OcclusionVisible) != 0;

    internal static void UpdateAppKind() =>
        SendPolicy(App, sel_registerName("setActivationPolicy:"), Lifted.Count > 0 || MacMenuBar.MenuOverOtherApp ? AccessoryApp : RegularApp);

    private static IntPtr Native(Window window) => window.TryGetPlatformHandle() is IMacOSTopLevelPlatformHandle handle ? handle.NSWindow : IntPtr.Zero;

    private static void OnWindowChanged(object? sender, Avalonia.AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Avalonia.Visual.IsVisibleProperty && sender is Window { IsVisible: false } window) Dispatcher.UIThread.Post(() => Restore(window));
    }

    private static void OnWindowClosed(object? sender, EventArgs e)
    {
        if (sender is Window window) Restore(window);
    }
}
