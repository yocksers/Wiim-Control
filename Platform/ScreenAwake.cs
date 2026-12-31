using System.Runtime.InteropServices;
using Tmds.DBus.Protocol;

namespace WiimControl;

static class ScreenAwake
{
    private static readonly AwakeRequest Request = new("Wiim Control shows the big player in full screen", screen: true);

    public static void Keep(bool on) => Request.Keep(on);
}

static class ComputerAwake
{
    private static readonly AwakeRequest Request = new("Wiim Control is playing music from this computer", screen: false);

    public static void Keep(bool on) => Request.Keep(on);
}

sealed class AwakeRequest(string reason, bool screen)
{
    private bool _wanted;
    private bool _held;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly WindowsRequest _windows = new(reason, screen);
    private readonly MacAssertion _mac = new(reason, screen);
    private readonly LinuxInhibit _linux = new(reason, screen);

    public void Keep(bool on)
    {
        if (on == _wanted) return;
        _wanted = on;
        _ = ApplyAsync();
    }

    private async Task ApplyAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            bool on = _wanted;
            if (on == _held) return;
            if (OperatingSystem.IsWindows()) _windows.Set(on);
            else if (OperatingSystem.IsMacOS()) _mac.Set(on);
            else if (OperatingSystem.IsLinux()) await _linux.SetAsync(on).ConfigureAwait(false);
            _held = on;
        }
        catch (Exception ex)
        {
            ErrorLog.Unexpected(screen ? "Keep the screen awake" : "Keep the computer awake", ex);
        }
        finally
        {
            _gate.Release();
        }
    }

    private sealed class WindowsRequest(string reason, bool screen)
    {
        private const int DisplayRequired = 0;
        private const int SystemRequired = 1;
        private const uint ContextVersion = 0;
        private const uint SimpleString = 1;
        private IntPtr _request;
        private IntPtr _reason;

        [StructLayout(LayoutKind.Sequential)]
        private struct ReasonContext
        {
            public uint Version;
            public uint Flags;
            public IntPtr SimpleReasonString;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr PowerCreateRequest(ref ReasonContext context);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PowerSetRequest(IntPtr request, int type);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PowerClearRequest(IntPtr request, int type);

        public void Set(bool on)
        {
            if (_request == IntPtr.Zero)
            {
                if (!on) return;
                _reason = Marshal.StringToHGlobalUni(reason);
                var context = new ReasonContext { Version = ContextVersion, Flags = SimpleString, SimpleReasonString = _reason };
                _request = PowerCreateRequest(ref context);
                if (_request == IntPtr.Zero || _request == new IntPtr(-1))
                {
                    _request = IntPtr.Zero;
                    throw new InvalidOperationException($"PowerCreateRequest failed ({Marshal.GetLastWin32Error()}).");
                }
            }
            if (on)
            {
                if (screen) PowerSetRequest(_request, DisplayRequired);
                PowerSetRequest(_request, SystemRequired);
            }
            else
            {
                if (screen) PowerClearRequest(_request, DisplayRequired);
                PowerClearRequest(_request, SystemRequired);
            }
        }
    }

    private sealed class MacAssertion(string reason, bool screen)
    {
        private const string IoKit = "/System/Library/Frameworks/IOKit.framework/IOKit";
        private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
        private const uint Utf8 = 0x08000100;
        private const uint LevelOn = 255;
        private const string PreventDisplaySleep = "PreventUserIdleDisplaySleep", PreventSystemSleep = "PreventUserIdleSystemSleep";
        private uint _assertion;

        [DllImport(CoreFoundation)]
        private static extern IntPtr CFStringCreateWithCString(IntPtr allocator, [MarshalAs(UnmanagedType.LPUTF8Str)] string text, uint encoding);

        [DllImport(CoreFoundation)]
        private static extern void CFRelease(IntPtr item);

        [DllImport(IoKit)]
        private static extern int IOPMAssertionCreateWithName(IntPtr type, uint level, IntPtr name, out uint assertion);

        [DllImport(IoKit)]
        private static extern int IOPMAssertionRelease(uint assertion);

        public void Set(bool on)
        {
            if (!on)
            {
                if (_assertion == 0) return;
                IOPMAssertionRelease(_assertion);
                _assertion = 0;
                return;
            }
            if (_assertion != 0) return;
            IntPtr type = CFStringCreateWithCString(IntPtr.Zero, screen ? PreventDisplaySleep : PreventSystemSleep, Utf8);
            IntPtr name = CFStringCreateWithCString(IntPtr.Zero, reason, Utf8);
            try
            {
                int result = IOPMAssertionCreateWithName(type, LevelOn, name, out uint assertion);
                if (result != 0) throw new InvalidOperationException($"IOPMAssertionCreateWithName failed ({result}).");
                _assertion = assertion;
            }
            finally
            {
                if (type != IntPtr.Zero) CFRelease(type);
                if (name != IntPtr.Zero) CFRelease(name);
            }
        }
    }

    private sealed class LinuxInhibit(string reason, bool screen)
    {
        private const string ScreenSaverService = "org.freedesktop.ScreenSaver";
        private const string ScreenSaverPath = "/org/freedesktop/ScreenSaver";
        private const string PortalService = "org.freedesktop.portal.Desktop";
        private const string PortalPath = "/org/freedesktop/portal/desktop";
        private const uint PortalSuspend = 4, PortalIdle = 8;
        private DBusConnection? _connection;
        private uint _cookie;
        private string _portalRequest = string.Empty;

        public async Task SetAsync(bool on)
        {
            if (!on)
            {
                Release();
                return;
            }
            if (_cookie != 0 || _portalRequest.Length > 0) return;
            string address = DBusAddress.Session ?? string.Empty;
            if (address.Length == 0) throw new InvalidOperationException("No desktop session bus.");
            _connection ??= await Connect(address).ConfigureAwait(false);
            try
            {
                if (screen) _cookie = await ScreenSaverInhibitAsync(_connection).ConfigureAwait(false);
                else _portalRequest = await PortalInhibitAsync(_connection).ConfigureAwait(false);
            }
            catch (DBusErrorReplyException)
            {
                if (screen) _portalRequest = await PortalInhibitAsync(_connection).ConfigureAwait(false);
                else _cookie = await ScreenSaverInhibitAsync(_connection).ConfigureAwait(false);
            }
        }

        private static async Task<DBusConnection> Connect(string address)
        {
            var connection = new DBusConnection(address);
            await connection.ConnectAsync().ConfigureAwait(false);
            return connection;
        }

        private Task<uint> ScreenSaverInhibitAsync(DBusConnection connection)
        {
            MessageBuffer message;
            var writer = connection.GetMessageWriter();
            try
            {
                writer.WriteMethodCallHeader(ScreenSaverService, ScreenSaverPath, ScreenSaverService, "Inhibit", "ss", MessageFlags.None);
                writer.WriteString("Wiim Control");
                writer.WriteString(reason);
                message = writer.CreateMessage();
            }
            finally
            {
                writer.Dispose();
            }
            return connection.CallMethodAsync(message, (Message m, object? _) => m.GetBodyReader().ReadUInt32(), null);
        }

        private Task<string> PortalInhibitAsync(DBusConnection connection)
        {
            MessageBuffer message;
            var writer = connection.GetMessageWriter();
            try
            {
                writer.WriteMethodCallHeader(PortalService, PortalPath, "org.freedesktop.portal.Inhibit", "Inhibit", "sua{sv}", MessageFlags.None);
                writer.WriteString(string.Empty);
                writer.WriteUInt32(screen ? PortalIdle : PortalSuspend);
                var options = writer.WriteDictionaryStart();
                writer.WriteDictionaryEntryStart();
                writer.WriteString("reason");
                writer.WriteVariantString(reason);
                writer.WriteDictionaryEnd(options);
                message = writer.CreateMessage();
            }
            finally
            {
                writer.Dispose();
            }
            return connection.CallMethodAsync(message, (Message m, object? _) => m.GetBodyReader().ReadObjectPathAsString(), null);
        }

        private void Release()
        {
            if (_connection == null) return;
            var writer = _connection.GetMessageWriter();
            try
            {
                if (_cookie != 0)
                {
                    writer.WriteMethodCallHeader(ScreenSaverService, ScreenSaverPath, ScreenSaverService, "UnInhibit", "u", MessageFlags.NoReplyExpected);
                    writer.WriteUInt32(_cookie);
                    _connection.TrySendMessage(writer.CreateMessage());
                }
                else if (_portalRequest.Length > 0)
                {
                    writer.WriteMethodCallHeader(PortalService, _portalRequest, "org.freedesktop.portal.Request", "Close", null, MessageFlags.NoReplyExpected);
                    _connection.TrySendMessage(writer.CreateMessage());
                }
            }
            finally
            {
                writer.Dispose();
                _cookie = 0;
                _portalRequest = string.Empty;
            }
        }
    }
}
