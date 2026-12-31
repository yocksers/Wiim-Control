using System.Runtime.Versioning;
using System.Threading.Channels;

namespace WiimControl;

[SupportedOSPlatform("macos")]
sealed class MacSoundCapture : IPcAudioCapture
{
    private const int MostQueued = 200;
    private readonly Channel<byte[]> _queue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(MostQueued)
    {
        FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true
    });
    private readonly MacSoundTap _tap;

    internal static bool Available => MacSoundTap.Available;

    public int SampleRate => _tap.SampleRate;
    public event Action<byte[]>? Pcm;
    public event Action? Stopped { add { } remove { } }

    public MacSoundCapture()
    {
        _tap = MacSoundTap.Open(null, "stream", (left, right, frames) => _queue.Writer.TryWrite(Pack(left, right, frames)))
            ?? throw new InvalidOperationException("macOS didn't open this computer's sound.");
        _ = Task.Run(SendAsync);
    }

    internal static byte[] Pack(float[] left, float[] right, int frames)
    {
        var both = new double[frames * AppSoundMixer.Channels];
        for (int i = 0; i < frames; i++)
        {
            both[i * 2] = left[i];
            both[i * 2 + 1] = right[i];
        }
        return AppSoundMixer.Pack(both);
    }

    private async Task SendAsync()
    {
        await foreach (var pcm in _queue.Reader.ReadAllAsync().ConfigureAwait(false)) Pcm?.Invoke(pcm);
    }

    public void Dispose()
    {
        _tap.Dispose();
        _queue.Writer.TryComplete();
    }
}
