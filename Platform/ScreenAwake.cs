using System.Runtime.InteropServices;
using Tmds.DBus.Protocol;

namespace WiimControl;

static class ScreenAwake
{
    private const string Reason = "Wiim Control shows the big player in full screen";
    private static bool _wanted;
    private static bool _held;
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static void Keep(bool on)
    {
        if (on == _wanted) return;
        _wanted = on;
        _ = ApplyAsync();
    }

    private static async Task ApplyAsync()
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            bool on = _wanted;
            if (on == _held) return;
            if (OperatingSystem.IsWindows()) WindowsRequest.Set(on);
            else if (OperatingSystem.IsMacOS()) MacAssertion.Set(on);
            else if (OperatingSystem.IsLinux()) await LinuxInhibit.SetAsync(on).ConfigureAwait(false);
            _held = on;
        }
        catch (Exception ex)
        {
            ErrorLog.Unexpected("Keep the screen awake", ex);
        }
        finally
        {
            Gate.Release();
        }
    }

    private static class WindowsRequest
    {
        private const int DisplayRequired = 0;
        private const int SystemRequired = 1;
        private const uint ContextVersion = 0;
        private const uint SimpleString = 1;
        private static IntPtr _request;
        private static IntPtr _reason;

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

        public static void Set(bool on)
        {
            if (_request == IntPtr.Zero)
            {
                if (!on) return;
                _reason = Marshal.StringToHGlobalUni(Reason);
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
                PowerSetRequest(_request, DisplayRequired);
                PowerSetRequest(_request, SystemRequired);
            }
            else
            {
                PowerClearRequest(_request, DisplayRequired);
                PowerClearRequest(_request, SystemRequired);
            }
        }
    }

    private static class MacAssertion
    {
        private const string IoKit = "/System/Library/Frameworks/IOKit.framework/IOKit";
        private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
        private const uint Utf8 = 0x08000100;
        private const uint LevelOn = 255;
        private const string PreventDisplaySleep = "PreventUserIdleDisplaySleep";
        private static uint _assertion;

        [DllImport(CoreFoundation)]
        private static extern IntPtr CFStringCreateWithCString(IntPtr allocator, [MarshalAs(UnmanagedType.LPUTF8Str)] string text, uint encoding);

        [DllImport(CoreFoundation)]
        private static extern void CFRelease(IntPtr item);

        [DllImport(IoKit)]
        private static extern int IOPMAssertionCreateWithName(IntPtr type, uint level, IntPtr name, out uint assertion);

        [DllImport(IoKit)]
        private static extern int IOPMAssertionRelease(uint assertion);

        public static void Set(bool on)
        {
            if (!on)
            {
                if (_assertion == 0) return;
                IOPMAssertionRelease(_assertion);
                _assertion = 0;
                return;
            }
            if (_assertion != 0) return;
            IntPtr type = CFStringCreateWithCString(IntPtr.Zero, PreventDisplaySleep, Utf8);
            IntPtr name = CFStringCreateWithCString(IntPtr.Zero, Reason, Utf8);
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

    private static class LinuxInhibit
    {
        private const string ScreenSaverService = "org.freedesktop.ScreenSaver";
        private const string ScreenSaverPath = "/org/freedesktop/ScreenSaver";
        private const string PortalService = "org.freedesktop.portal.Desktop";
        private const string PortalPath = "/org/freedesktop/portal/desktop";
        private const uint PortalIdle = 8;
        private static DBusConnection? _connection;
        private static uint _cookie;
        private static string _portalRequest = string.Empty;

        public static async Task SetAsync(bool on)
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
                _cookie = await ScreenSaverInhibitAsync(_connection).ConfigureAwait(false);
            }
            catch (DBusErrorReplyException)
            {
                _portalRequest = await PortalInhibitAsync(_connection).ConfigureAwait(false);
            }
        }

        private static async Task<DBusConnection> Connect(string address)
        {
            var connection = new DBusConnection(address);
            await connection.ConnectAsync().ConfigureAwait(false);
            return connection;
        }

        private static Task<uint> ScreenSaverInhibitAsync(DBusConnection connection)
        {
            MessageBuffer message;
            var writer = connection.GetMessageWriter();
            try
            {
                writer.WriteMethodCallHeader(ScreenSaverService, ScreenSaverPath, ScreenSaverService, "Inhibit", "ss", MessageFlags.None);
                writer.WriteString("Wiim Control");
                writer.WriteString(Reason);
                message = writer.CreateMessage();
            }
            finally
            {
                writer.Dispose();
            }
            return connection.CallMethodAsync(message, (Message m, object? _) => m.GetBodyReader().ReadUInt32(), null);
        }

        private static Task<string> PortalInhibitAsync(DBusConnection connection)
        {
            MessageBuffer message;
            var writer = connection.GetMessageWriter();
            try
            {
                writer.WriteMethodCallHeader(PortalService, PortalPath, "org.freedesktop.portal.Inhibit", "Inhibit", "sua{sv}", MessageFlags.None);
                writer.WriteString(string.Empty);
                writer.WriteUInt32(PortalIdle);
                var options = writer.WriteDictionaryStart();
                writer.WriteDictionaryEntryStart();
                writer.WriteString("reason");
                writer.WriteVariantString(Reason);
                writer.WriteDictionaryEnd(options);
                message = writer.CreateMessage();
            }
            finally
            {
                writer.Dispose();
            }
            return connection.CallMethodAsync(message, (Message m, object? _) => m.GetBodyReader().ReadObjectPathAsString(), null);
        }

        private static void Release()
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
