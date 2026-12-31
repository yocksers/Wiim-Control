using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;

namespace WiimControl;

static class MacMenuBar
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    private const string AppKit = "/System/Library/Frameworks/AppKit.framework/AppKit";
    private const string ObserverClassName = "WiimControlMenuObserver";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void NotificationHandler(IntPtr self, IntPtr selector, IntPtr notification);

    [DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
    [DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
    [DllImport(ObjC)] private static extern IntPtr objc_allocateClassPair(IntPtr superclass, string name, IntPtr extraBytes);
    [DllImport(ObjC)] private static extern void objc_registerClassPair(IntPtr cls);
    [DllImport(ObjC)] [return: MarshalAs(UnmanagedType.U1)] private static extern bool class_addMethod(IntPtr cls, IntPtr selector, IntPtr imp, string types);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void SendObserver(IntPtr receiver, IntPtr selector, IntPtr observer, IntPtr action, IntPtr name, IntPtr sender);

    private static readonly NotificationHandler Opened = (_, _, _) => Guarded(MenuOpened);
    private static readonly NotificationHandler Closed = (_, _, _) => Guarded(MenuClosed);
    private static IntPtr _observer;
    private static IReadOnlyList<Window>? _windows;

    internal static bool MenuOverOtherApp { get; private set; }

    internal static bool NeedsMenuBarApp(bool regularApp, bool inFront, bool windowHere, bool ownFullScreen) =>
        regularApp && !inFront && !windowHere && !ownFullScreen;

    [SupportedOSPlatform("macos")]
    internal static void Watch(IReadOnlyList<Window> windows)
    {
        _windows = windows;
        if (_observer != IntPtr.Zero) return;
        Guarded(() =>
        {
            var appKit = NativeLibrary.Load(AppKit);
            var cls = objc_allocateClassPair(objc_getClass("NSObject"), ObserverClassName, IntPtr.Zero);
            if (cls == IntPtr.Zero) return;
            var opened = sel_registerName("wiimMenuOpened:");
            var closed = sel_registerName("wiimMenuClosed:");
            class_addMethod(cls, opened, Marshal.GetFunctionPointerForDelegate(Opened), "v@:@");
            class_addMethod(cls, closed, Marshal.GetFunctionPointerForDelegate(Closed), "v@:@");
            objc_registerClassPair(cls);
            _observer = Send(Send(cls, sel_registerName("alloc")), sel_registerName("init"));
            var center = Send(objc_getClass("NSNotificationCenter"), sel_registerName("defaultCenter"));
            var observe = sel_registerName("addObserver:selector:name:object:");
            SendObserver(center, observe, _observer, opened, NotificationName(appKit, "NSMenuDidBeginTrackingNotification"), IntPtr.Zero);
            SendObserver(center, observe, _observer, closed, NotificationName(appKit, "NSMenuDidEndTrackingNotification"), IntPtr.Zero);
        });
    }

    private static IntPtr NotificationName(IntPtr library, string name) => Marshal.ReadIntPtr(NativeLibrary.GetExport(library, name));

    private static void MenuOpened()
    {
        var open = _windows?.Where(w => w.IsVisible && w.ShowInTaskbar).ToList() ?? [];
        if (!NeedsMenuBarApp(MacWindows.IsRegularApp, MacWindows.IsAppInFront, open.Any(MacWindows.IsOnActiveSpace),
                open.Any(w => w.WindowState == WindowState.FullScreen))) return;
        MenuOverOtherApp = true;
        MacWindows.UpdateAppKind();
    }

    private static void MenuClosed()
    {
        if (!MenuOverOtherApp) return;
        MenuOverOtherApp = false;
        MacWindows.UpdateAppKind();
    }

    private static void Guarded(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Mac menu bar", ex);
        }
    }
}
