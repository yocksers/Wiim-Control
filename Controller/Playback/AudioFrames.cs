namespace WiimControl;

sealed record AudioFrame(byte[] Data, int SampleRate, int Channels, int Bitrate, int Samples);

sealed class AudioFrameReader(Stream source, bool aac)
{
    private const int MaxFrameBytes = 8192;
    private static readonly int[] Mpeg1Bitrates = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320];
    private static readonly int[] Mpeg2Bitrates = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160];
    private static readonly int[] Mpeg1Rates = [44100, 48000, 32000];
    private static readonly int[] AacRates = [96000, 88200, 64000, 48000, 44100, 32000, 24000, 22050, 16000, 12000, 11025, 8000, 7350];

    private readonly byte[] _buffer = new byte[MaxFrameBytes * 4];
    private int _start, _end;

    public static bool Handles(string contentType, out bool isAac)
    {
        isAac = contentType is "audio/aac" or "audio/aacp" or "audio/x-aac";
        return isAac || contentType is "audio/mpeg" or "audio/mp3" or "audio/mpeg3";
    }

    public async Task<AudioFrame?> NextAsync(CancellationToken token = default)
    {
        while (true)
        {
            if (!await FillAsync(aac ? 7 : 4, token).ConfigureAwait(false)) return null;
            var header = _buffer.AsSpan(_start, _end - _start);
            if ((aac ? ReadAac(header) : ReadMp3(header)) is { } info && info.Length <= MaxFrameBytes)
            {
                if (!await FillAsync(info.Length, token).ConfigureAwait(false)) return null;
                var data = _buffer.AsSpan(_start, info.Length).ToArray();
                _start += info.Length;
                return new AudioFrame(data, info.SampleRate, info.Channels, info.Bitrate, info.Samples);
            }
            _start++;
        }
    }

    private async Task<bool> FillAsync(int needed, CancellationToken token)
    {
        while (_end - _start < needed)
        {
            if (_start > 0)
            {
                Buffer.BlockCopy(_buffer, _start, _buffer, 0, _end - _start);
                _end -= _start;
                _start = 0;
            }
            int read = await source.ReadAsync(_buffer.AsMemory(_end), token).ConfigureAwait(false);
            if (read == 0) return false;
            _end += read;
        }
        return true;
    }

    internal readonly record struct FrameInfo(int Length, int SampleRate, int Channels, int Bitrate, int Samples);

    internal static FrameInfo? ReadMp3(ReadOnlySpan<byte> h)
    {
        if (h.Length < 4 || h[0] != 0xFF || (h[1] & 0xE0) != 0xE0) return null;
        int version = (h[1] >> 3) & 3, layer = (h[1] >> 1) & 3;
        if (version == 1 || layer != 1) return null;
        int bitrateIndex = h[2] >> 4, rateIndex = (h[2] >> 2) & 3;
        if (bitrateIndex is 0 or 15 || rateIndex == 3) return null;
        bool mpeg1 = version == 3;
        int bitrate = (mpeg1 ? Mpeg1Bitrates : Mpeg2Bitrates)[bitrateIndex];
        int rate = Mpeg1Rates[rateIndex] / (mpeg1 ? 1 : version == 2 ? 2 : 4);
        int padding = (h[2] >> 1) & 1;
        int length = (mpeg1 ? 144000 : 72000) * bitrate / rate + padding;
        int channels = (h[3] >> 6) == 3 ? 1 : 2;
        return new FrameInfo(length, rate, channels, bitrate * 1000, mpeg1 ? 1152 : 576);
    }

    internal static FrameInfo? ReadAac(ReadOnlySpan<byte> h)
    {
        if (h.Length < 7 || h[0] != 0xFF || (h[1] & 0xF6) != 0xF0) return null;
        int rateIndex = (h[2] >> 2) & 0xF;
        if (rateIndex >= AacRates.Length) return null;
        int channels = ((h[2] & 1) << 2) | (h[3] >> 6);
        int length = ((h[3] & 0x03) << 11) | (h[4] << 3) | (h[5] >> 5);
        int headerLength = (h[1] & 1) == 1 ? 7 : 9;
        if (channels == 0 || length <= headerLength) return null;
        int rate = AacRates[rateIndex];
        int samples = 1024 * ((h[6] & 3) + 1);
        return new FrameInfo(length, rate, channels, (int)((long)length * 8 * rate / samples), samples);
    }
}
