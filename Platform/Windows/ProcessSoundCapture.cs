using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace WiimControl;

[ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IActivateAudioInterfaceAsyncOperation
{
    [PreserveSig] int GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object? activated);
}

[ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IActivateAudioInterfaceCompletionHandler
{
    [PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation);
}

[ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAgileObject;

[SupportedOSPlatform("windows")]
sealed class ProcessSoundCapture : IAppStreamCapture
{
    private const int Channels = 2;
    private const string LoopbackDevice = "VAD\\Process_Loopback";
    private const int SharedMode = 0;
    private const int LoopbackFlag = 0x00020000;
    private const int ConvertFlag = unchecked((int)0x80000000);
    private const int GoodConversionFlag = 0x08000000;
    private const long BufferDuration = 2_000_000;
    private const uint SilentFlag = 0x2;
    private const short BlobType = 65;
    private const short FloatFormat = 3;
    private const int PollMs = 10;
    private static readonly TimeSpan ActivationTimeout = TimeSpan.FromSeconds(3);
    private static readonly Guid AudioClientId = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
    private static readonly Guid CaptureClientId = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317");

    [DllImport("Mmdevapi.dll", ExactSpelling = true)]
    private static extern int ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string device, ref Guid iid, ref BlobVariant parameters,
        IActivateAudioInterfaceCompletionHandler handler, out IActivateAudioInterfaceAsyncOperation operation);

    [StructLayout(LayoutKind.Sequential)]
    private struct BlobVariant
    {
        public short Type;
        private readonly short _reserved1;
        private readonly short _reserved2;
        private readonly short _reserved3;
        public int Size;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LoopbackParameters
    {
        public int ActivationType;
        public int ProcessId;
        public int Mode;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public short Tag;
        public short Channels;
        public int Rate;
        public int BytesPerSecond;
        public short FrameBytes;
        public short Bits;
        public short Extra;
    }

    private sealed class Completion : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        internal readonly TaskCompletionSource<(int Result, object? Client)> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
        {
            int call = operation.GetActivateResult(out int result, out var client);
            Done.TrySetResult((call != 0 ? call : result, client));
            return 0;
        }
    }

    private readonly int _processId;
    private readonly int _rate;
    private readonly Action<float[], int> _heard;
    private readonly Thread _thread;
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _stopping;
    private volatile bool _ended;

    public bool Ended => _ended;

    internal ProcessSoundCapture(int processId, int rate, Action<float[], int> heard)
    {
        _processId = processId;
        _rate = rate;
        _heard = heard;
        _thread = new Thread(Run) { IsBackground = true, Name = "App sound capture" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
        _started.Task.GetAwaiter().GetResult();
    }

    private void Run()
    {
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        try
        {
            client = Activate(_processId);
            Initialize(client, _rate);
            var captureId = CaptureClientId;
            Check(client.GetService(ref captureId, out var captureObject));
            capture = (IAudioCaptureClient)captureObject;
            Check(client.Start());
            _started.TrySetResult();
            Pump(capture);
            client.Stop();
        }
        catch (Exception ex) { _started.TrySetException(ex); }
        finally
        {
            if (capture != null) Marshal.ReleaseComObject(capture);
            if (client != null) Marshal.ReleaseComObject(client);
            _ended = true;
        }
    }

    private static IAudioClient Activate(int processId)
    {
        IntPtr parameters = Marshal.AllocHGlobal(Marshal.SizeOf<LoopbackParameters>());
        try
        {
            Marshal.StructureToPtr(new LoopbackParameters { ActivationType = 1, ProcessId = processId, Mode = 0 }, parameters, false);
            var variant = new BlobVariant { Type = BlobType, Size = Marshal.SizeOf<LoopbackParameters>(), Data = parameters };
            var completion = new Completion();
            var id = AudioClientId;
            Check(ActivateAudioInterfaceAsync(LoopbackDevice, ref id, ref variant, completion, out var operation));
            if (!completion.Done.Task.Wait(ActivationTimeout)) throw new InvalidOperationException("Windows didn't open the app's sound.");
            GC.KeepAlive(operation);
            var (result, client) = completion.Done.Task.Result;
            Check(result);
            return client as IAudioClient ?? throw new InvalidOperationException("Windows didn't open the app's sound.");
        }
        finally { Marshal.FreeHGlobal(parameters); }
    }

    private static void Initialize(IAudioClient client, int rate)
    {
        IntPtr format = Marshal.AllocHGlobal(Marshal.SizeOf<WaveFormat>());
        try
        {
            const short frameBytes = Channels * sizeof(float);
            Marshal.StructureToPtr(new WaveFormat
            {
                Tag = FloatFormat, Channels = Channels, Rate = rate, BytesPerSecond = rate * frameBytes, FrameBytes = frameBytes, Bits = 32
            }, format, false);
            Check(client.Initialize(SharedMode, LoopbackFlag | ConvertFlag | GoodConversionFlag, BufferDuration, 0, format, IntPtr.Zero));
        }
        finally { Marshal.FreeHGlobal(format); }
    }

    private void Pump(IAudioCaptureClient capture)
    {
        var samples = new float[_rate / 10 * Channels];
        while (!_stopping)
        {
            Thread.Sleep(PollMs);
            while (true)
            {
                if (capture.GetNextPacketSize(out uint packet) != 0) return;
                if (packet == 0) break;
                if (capture.GetBuffer(out var data, out uint frames, out uint flags, out _, out _) != 0) break;
                int count = (int)frames * Channels;
                if (samples.Length < count) samples = new float[count];
                if ((flags & SilentFlag) != 0) Array.Clear(samples, 0, count);
                else Marshal.Copy(data, samples, 0, count);
                capture.ReleaseBuffer(frames);
                _heard(samples, count);
            }
        }
    }

    private static void Check(int hresult)
    {
        if (hresult < 0) Marshal.ThrowExceptionForHR(hresult);
    }

    public void Dispose()
    {
        _stopping = true;
        if (Thread.CurrentThread != _thread) _thread.Join(1000);
    }
}
