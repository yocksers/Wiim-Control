using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace WiimControl;

[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionManager2
{
    [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, uint streamFlags, out IntPtr sessionControl);
    [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, uint streamFlags, out IntPtr audioVolume);
    [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator? sessionEnum);
}

[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionEnumerator
{
    [PreserveSig] int GetCount(out int sessionCount);
    [PreserveSig] int GetSession(int sessionCount, [MarshalAs(UnmanagedType.IUnknown)] out object? session);
}

[ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionControl2
{
    [PreserveSig] int GetState(out int state);
    [PreserveSig] int GetDisplayName(out IntPtr name);
    [PreserveSig] int SetDisplayName(IntPtr value, IntPtr eventContext);
    [PreserveSig] int GetIconPath(out IntPtr path);
    [PreserveSig] int SetIconPath(IntPtr value, IntPtr eventContext);
    [PreserveSig] int GetGroupingParam(out Guid groupingParam);
    [PreserveSig] int SetGroupingParam(IntPtr groupingParam, IntPtr eventContext);
    [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
    [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
    [PreserveSig] int GetSessionIdentifier(out IntPtr id);
    [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
    [PreserveSig] int GetProcessId(out uint processId);
}

enum AppAudio { Unknown, None, Idle, Active }

[SupportedOSPlatform("windows")]
static class AudioSessions
{
    private const int Render = 0;
    private const int DeviceStateActive = 1;
    private const int ClassContextAll = 23;
    private const int SessionActive = 1;
    private const int MinProcessName = 4;
    private static readonly Guid MMDeviceEnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid SessionManagerId = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");

    internal static bool Matches(string appId, string processName) =>
        processName.Length >= MinProcessName && appId.Contains(processName, StringComparison.OrdinalIgnoreCase);

    internal static AppAudio AudioOf(string appId)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(appId)) return AppAudio.Unknown;
        bool idle = false;
        foreach (var (processId, active) in Sessions())
        {
            if (ProcessName(processId) is not { } name || !Matches(appId, name)) continue;
            if (active) return AppAudio.Active;
            idle = true;
        }
        if (idle) return AppAudio.Idle;
        return RunningProcessMatches(appId) ? AppAudio.None : AppAudio.Unknown;
    }

    private static bool RunningProcessMatches(string appId)
    {
        var processes = Process.GetProcesses();
        try { return processes.Any(p => Matches(appId, p.ProcessName)); }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    private static string? ProcessName(uint processId)
    {
        if (processId == 0) return null;
        try
        {
            using var process = Process.GetProcessById((int)processId);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return null; }
    }

    internal static List<(uint ProcessId, bool Active)> Sessions()
    {
        var found = new List<(uint, bool)>();
        IMMDeviceEnumerator? enumerator = null;
        IMMDeviceCollection? devices = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(MMDeviceEnumeratorClass)!)!;
            if (enumerator.EnumAudioEndpoints(Render, DeviceStateActive, out devices) != 0 || devices == null) return found;
            devices.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                if (devices.Item(i, out var device) != 0 || device == null) continue;
                try { AddSessions(device, found); }
                finally { Marshal.ReleaseComObject(device); }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException) { }
        finally
        {
            if (devices != null) Marshal.ReleaseComObject(devices);
            if (enumerator != null) Marshal.ReleaseComObject(enumerator);
        }
        return found;
    }

    private static void AddSessions(IMMDevice device, List<(uint, bool)> found)
    {
        var id = SessionManagerId;
        if (device.Activate(ref id, ClassContextAll, IntPtr.Zero, out var managerObject) != 0) return;
        var manager = (IAudioSessionManager2)managerObject;
        IAudioSessionEnumerator? sessions = null;
        try
        {
            if (manager.GetSessionEnumerator(out sessions) != 0 || sessions == null) return;
            sessions.GetCount(out int count);
            for (int i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var sessionObject) != 0 || sessionObject is not IAudioSessionControl2 session) continue;
                try
                {
                    if (session.GetProcessId(out uint processId) < 0) continue;
                    session.GetState(out int state);
                    found.Add((processId, state == SessionActive));
                }
                finally { Marshal.ReleaseComObject(session); }
            }
        }
        finally
        {
            if (sessions != null) Marshal.ReleaseComObject(sessions);
            Marshal.ReleaseComObject(manager);
        }
    }
}
