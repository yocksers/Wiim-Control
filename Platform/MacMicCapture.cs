using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace WiimControl;

[SupportedOSPlatform("macos")]
sealed class MacMicCapture : IMicCapture
{
    private const string CoreAudio = "/System/Library/Frameworks/CoreAudio.framework/CoreAudio";
    private const int BufferListHeader = 8;
    private const int BufferSize = 16;
    private const uint NominalSampleRate = 0x6E737274;
    private const uint VolumeDecibels = 0x766F6C64;
    private const uint VolumeRangeDecibels = 0x76646223;
    private const uint ScopeGlobal = 0x676C6F62;
    private const uint ScopeInput = 0x696E7074;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int IoProc(uint device, IntPtr now, IntPtr input, IntPtr inputTime, IntPtr output, IntPtr outputTime, IntPtr client);

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyAddress
    {
        public uint Selector;
        public uint Scope;
        public uint Element;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ValueRange
    {
        public double Minimum;
        public double Maximum;
    }

    [DllImport(CoreAudio)] private static extern int AudioDeviceCreateIOProcID(uint device, IntPtr proc, IntPtr client, out IntPtr procId);
    [DllImport(CoreAudio)] private static extern int AudioDeviceDestroyIOProcID(uint device, IntPtr procId);
    [DllImport(CoreAudio)] private static extern int AudioDeviceStart(uint device, IntPtr procId);
    [DllImport(CoreAudio)] private static extern int AudioDeviceStop(uint device, IntPtr procId);
    [DllImport(CoreAudio)] private static extern int AudioObjectGetPropertyData(uint objectId, ref PropertyAddress address, uint qualifierSize, IntPtr qualifier,
        ref uint dataSize, out double data);
    [DllImport(CoreAudio)] private static extern int AudioObjectGetPropertyData(uint objectId, ref PropertyAddress address, uint qualifierSize, IntPtr qualifier,
        ref uint dataSize, out float data);
    [DllImport(CoreAudio)] private static extern int AudioObjectGetPropertyData(uint objectId, ref PropertyAddress address, uint qualifierSize, IntPtr qualifier,
        ref uint dataSize, out ValueRange data);

    private readonly IoProc _proc;
    private readonly SampleRing _ring = new(AudioSamples.RingSize);
    private float[] _samples = new float[4096];
    private float[] _mono = new float[4096];
    private uint _device;
    private IntPtr _procId;

    private MacMicCapture() => _proc = OnAudio;

    public int SampleRate { get; private set; } = 48000;

    internal static MacMicCapture? Open(string? uid)
    {
        string? wanted = uid is { Length: > 0 } ? uid : MacAudioOutputs.DefaultInputId();
        if (wanted == null) return null;
        uint device = MacAudioOutputs.DeviceOf(wanted);
        if (device == 0) return null;
        var capture = new MacMicCapture();
        if (capture.Start(device)) return capture;
        capture.Dispose();
        return null;
    }

    internal static double? BelowMaximum(string? uid)
    {
        string? wanted = uid is { Length: > 0 } ? uid : MacAudioOutputs.DefaultInputId();
        if (wanted == null) return null;
        uint device = MacAudioOutputs.DeviceOf(wanted);
        if (device == 0) return null;
        foreach (uint element in new uint[] { 0, 1 })
        {
            var level = new PropertyAddress { Selector = VolumeDecibels, Scope = ScopeInput, Element = element };
            var range = new PropertyAddress { Selector = VolumeRangeDecibels, Scope = ScopeInput, Element = element };
            uint levelSize = sizeof(float), rangeSize = (uint)Marshal.SizeOf<ValueRange>();
            if (AudioObjectGetPropertyData(device, ref level, 0, IntPtr.Zero, ref levelSize, out float db) == 0 &&
                AudioObjectGetPropertyData(device, ref range, 0, IntPtr.Zero, ref rangeSize, out ValueRange limits) == 0)
                return Math.Max(0, limits.Maximum - db);
        }
        return 0;
    }

    internal static double? Gain(string? uid)
    {
        string? wanted = uid is { Length: > 0 } ? uid : MacAudioOutputs.DefaultInputId();
        if (wanted == null) return null;
        uint device = MacAudioOutputs.DeviceOf(wanted);
        if (device == 0) return null;
        foreach (uint element in new uint[] { 0, 1 })
        {
            var level = new PropertyAddress { Selector = VolumeDecibels, Scope = ScopeInput, Element = element };
            uint size = sizeof(float);
            if (AudioObjectGetPropertyData(device, ref level, 0, IntPtr.Zero, ref size, out float db) == 0) return db;
        }
        return 0;
    }

    private bool Start(uint device)
    {
        _device = device;
        var rateAddress = new PropertyAddress { Selector = NominalSampleRate, Scope = ScopeGlobal };
        uint rateSize = sizeof(double);
        if (AudioObjectGetPropertyData(device, ref rateAddress, 0, IntPtr.Zero, ref rateSize, out double rate) == 0 && rate >= 8000)
            SampleRate = (int)Math.Round(rate);
        if (AudioDeviceCreateIOProcID(device, Marshal.GetFunctionPointerForDelegate(_proc), IntPtr.Zero, out _procId) != 0 || _procId == IntPtr.Zero)
            return false;
        return AudioDeviceStart(device, _procId) == 0;
    }

    private int OnAudio(uint device, IntPtr now, IntPtr input, IntPtr inputTime, IntPtr output, IntPtr outputTime, IntPtr client)
    {
        try
        {
            if (input == IntPtr.Zero || Marshal.ReadInt32(input) < 1) return 0;
            IntPtr buffer = input + BufferListHeader;
            int channels = Marshal.ReadInt32(buffer);
            int bytes = Marshal.ReadInt32(buffer, 4);
            IntPtr data = Marshal.ReadIntPtr(buffer, 8);
            int count = bytes / sizeof(float);
            if (data == IntPtr.Zero || count <= 0 || channels <= 0) return 0;
            if (_samples.Length < count) _samples = new float[count];
            Marshal.Copy(data, _samples, 0, count);
            int frames = count / channels;
            if (_mono.Length < frames) _mono = new float[frames];
            for (int f = 0; f < frames; f++) _mono[f] = _samples[f * channels];
            _ring.Push(_mono, _mono, frames);
        }
        catch (Exception ex) { ErrorLog.Unexpected("Microphone", ex); }
        return 0;
    }

    public void CopyRecent(float[] destination) => _ring.CopyRecent(destination, AudioChannel.Left);

    public void Dispose()
    {
        if (_device != 0 && _procId != IntPtr.Zero)
        {
            AudioDeviceStop(_device, _procId);
            AudioDeviceDestroyIOProcID(_device, _procId);
        }
        _procId = IntPtr.Zero;
        _device = 0;
    }
}
