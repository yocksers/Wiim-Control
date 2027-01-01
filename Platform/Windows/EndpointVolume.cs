using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace WiimControl;

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioEndpointVolume
{
    [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
    [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
    [PreserveSig] int GetChannelCount(out uint count);
    [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid eventContext);
    [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid eventContext);
    [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
    [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
    [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid eventContext);
    [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext);
    [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
    [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    [PreserveSig] int GetVolumeStepInfo(out uint step, out uint stepCount);
    [PreserveSig] int VolumeStepUp(ref Guid eventContext);
    [PreserveSig] int VolumeStepDown(ref Guid eventContext);
    [PreserveSig] int QueryHardwareSupport(out uint mask);
    [PreserveSig] int GetVolumeRange(out float minDb, out float maxDb, out float incrementDb);
}

[SupportedOSPlatform("windows")]
static class EndpointVolume
{
    private static readonly Guid MMDeviceEnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid EndpointVolumeId = new("5CDF2C82-841E-4546-9722-0CF74078229A");
    private const int ClassContextAll = 23;
    private const int Render = 0;
    private const int Multimedia = 1;

    internal static DeviceVolume? Get() => Use<DeviceVolume?>(v =>
        v.GetMasterVolumeLevelScalar(out float level) == 0 && v.GetMute(out bool muted) == 0
            ? new DeviceVolume((int)Math.Round(level * 100), muted)
            : null);

    internal static bool SetVolume(int volume) => Use(v =>
    {
        var context = Guid.Empty;
        return v.SetMasterVolumeLevelScalar(volume / 100f, ref context) == 0;
    });

    internal static bool SetMuted(bool muted) => Use(v =>
    {
        var context = Guid.Empty;
        return v.SetMute(muted, ref context) == 0;
    });

    internal static double? InputBelowMaximum(string? deviceId) => Use<double?>(v =>
        v.GetVolumeRange(out _, out float max, out _) == 0 && v.GetMasterVolumeLevel(out float level) == 0 ? Math.Max(0, max - level) : null,
        deviceId, input: true);

    internal static double? InputGain(string? deviceId) =>
        Use<double?>(v => v.GetMasterVolumeLevel(out float level) == 0 ? level : null, deviceId, input: true);

    private static T? Use<T>(Func<IAudioEndpointVolume, T> action, string? deviceId = null, bool input = false)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioEndpointVolume? volume = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(MMDeviceEnumeratorClass)!)!;
            bool found = deviceId is { Length: > 0 } wanted && enumerator.GetDevice(wanted, out device) == 0 && device != null;
            if (!found && ((input ? enumerator.GetDefaultAudioEndpoint(1, 0, out device) : enumerator.GetDefaultAudioEndpoint(Render, Multimedia, out device)) != 0 ||
                           device == null)) return default;
            var id = EndpointVolumeId;
            if (device == null || device.Activate(ref id, ClassContextAll, IntPtr.Zero, out var volumeObject) != 0) return default;
            volume = (IAudioEndpointVolume)volumeObject;
            return action(volume);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
        {
            return default;
        }
        finally
        {
            if (volume != null) Marshal.ReleaseComObject(volume);
            if (device != null) Marshal.ReleaseComObject(device);
            if (enumerator != null) Marshal.ReleaseComObject(enumerator);
        }
    }
}
