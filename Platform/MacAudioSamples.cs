using System.Runtime.Versioning;

namespace WiimControl;

[SupportedOSPlatform("macos")]
sealed class MacAudioSamples : IAudioSamples
{
    private readonly SampleRing _ring = new(AudioSamples.RingSize);
    private MacSoundTap? _tap;

    internal static bool Available => MacSoundTap.Available;

    internal static MacAudioSamples? Open(string? outputId)
    {
        var samples = new MacAudioSamples();
        samples._tap = MacSoundTap.Open(outputId, "VU meters", samples._ring.Push);
        return samples._tap == null ? null : samples;
    }

    public int SampleRate => _tap?.SampleRate ?? 48000;

    public void CopyRecent(float[] destination, AudioChannel channel = AudioChannel.Mix) => _ring.CopyRecent(destination, channel);

    public void Dispose() => _tap?.Dispose();
}
