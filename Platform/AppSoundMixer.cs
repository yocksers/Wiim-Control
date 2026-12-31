namespace WiimControl;

sealed class AppSoundMixer(int sampleRate)
{
    internal const int Channels = 2;
    private const int OutputBytes = 3;
    private const int FullScale = 1 << 23;
    private static readonly TimeSpan Late = TimeSpan.FromMilliseconds(100);
    private readonly int _capacity = sampleRate * 3;
    private readonly int _tooMany = sampleRate / 4;
    private readonly int _keep = sampleRate / 20;
    private readonly List<Input> _inputs = [];

    internal sealed class Input(int frames)
    {
        internal readonly float[] Samples = new float[frames * Channels];
        internal int Start;
        internal int Frames;
        internal TimeSpan LastWrite = TimeSpan.MinValue;
    }

    internal int InputCount { get { lock (_inputs) return _inputs.Count; } }

    internal Input Add()
    {
        var input = new Input(_capacity);
        lock (_inputs) _inputs.Add(input);
        return input;
    }

    internal void Remove(Input input)
    {
        lock (_inputs) _inputs.Remove(input);
    }

    internal void Write(Input input, ReadOnlySpan<float> samples, TimeSpan now)
    {
        lock (_inputs)
        {
            input.LastWrite = now;
            int frames = samples.Length / Channels;
            if (frames > _capacity)
            {
                samples = samples[((frames - _capacity) * Channels)..];
                frames = _capacity;
            }
            Skip(input, input.Frames + frames - _capacity);
            int at = (input.Start + input.Frames) % _capacity * Channels;
            for (int i = 0; i < frames * Channels; i++)
            {
                input.Samples[at] = samples[i];
                if (++at == input.Samples.Length) at = 0;
            }
            input.Frames += frames;
        }
    }

    internal byte[]? Mix(TimeSpan now)
    {
        lock (_inputs)
        {
            int frames = int.MaxValue;
            foreach (var input in _inputs)
                if (input.LastWrite != TimeSpan.MinValue && (input.Frames > 0 || now - input.LastWrite < Late)) frames = Math.Min(frames, input.Frames);
            if (frames is 0 or int.MaxValue) return null;
            var sum = new double[frames * Channels];
            foreach (var input in _inputs.Where(i => i.Frames >= frames))
            {
                int at = input.Start * Channels;
                for (int i = 0; i < sum.Length; i++)
                {
                    sum[i] += input.Samples[at];
                    if (++at == input.Samples.Length) at = 0;
                }
                Skip(input, frames);
                if (input.Frames > _tooMany) Skip(input, input.Frames - _keep);
            }
            return Pack(sum);
        }
    }

    private void Skip(Input input, int frames)
    {
        if (frames <= 0) return;
        frames = Math.Min(frames, input.Frames);
        input.Start = (input.Start + frames) % _capacity;
        input.Frames -= frames;
    }

    internal static byte[] Pack(ReadOnlySpan<double> samples)
    {
        var output = new byte[samples.Length * OutputBytes];
        for (int i = 0; i < samples.Length; i++)
        {
            int value = (int)Math.Clamp(Math.Round(samples[i] * FullScale), -FullScale, FullScale - 1);
            output[i * OutputBytes] = (byte)value;
            output[i * OutputBytes + 1] = (byte)(value >> 8);
            output[i * OutputBytes + 2] = (byte)(value >> 16);
        }
        return output;
    }
}
