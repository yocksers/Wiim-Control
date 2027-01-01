using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace WiimControl;

interface IMicCapture : IDisposable
{
    int SampleRate { get; }
    void CopyRecent(float[] destination);
}

static class MicInputs
{
    private static readonly Regex PulseDb = new(@"/\s*(-?\d+(?:\.\d+)?)\s*dB", RegexOptions.CultureInvariant);

    internal static List<(string Id, string Name)> List()
    {
        try
        {
            if (OperatingSystem.IsWindows()) return OutputDeviceMonitor.GetActiveInputDevices();
            if (OperatingSystem.IsMacOS()) return MacAudioOutputs.ListInputs();
            if (OperatingSystem.IsLinux()) return LinuxSources();
        }
        catch (Exception ex) { ErrorLog.Unexpected("Microphones", ex); }
        return [];
    }

    internal static string? DefaultId()
    {
        try
        {
            if (OperatingSystem.IsWindows()) return OutputDeviceMonitor.GetDefaultInputId();
            if (OperatingSystem.IsMacOS()) return MacAudioOutputs.DefaultInputId();
            if (OperatingSystem.IsLinux() && ComputerOutputs.Pactl("get-default-source")?.Trim() is { Length: > 0 } source && !source.Contains(' ')) return source;
        }
        catch (Exception) { }
        return null;
    }

    internal static IMicCapture? Open(string? id)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return WindowsMicCapture.Open(id);
            if (OperatingSystem.IsMacOS()) return MacMicCapture.Open(id);
            if (OperatingSystem.IsLinux()) return LinuxMicCapture.Open(id);
        }
        catch (Exception ex) { ErrorLog.Unexpected("Microphone", ex); }
        return null;
    }

    internal static double? BelowMaximum(string? id)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return EndpointVolume.InputBelowMaximum(id);
            if (OperatingSystem.IsMacOS()) return MacMicCapture.BelowMaximum(id);
            if (OperatingSystem.IsLinux()) return PulseBelowMaximum(ComputerOutputs.Pactl("get-source-volume", id is { Length: > 0 } ? id : "@DEFAULT_SOURCE@"));
        }
        catch (Exception) { }
        return null;
    }

    internal static double? Gain(string? id)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return EndpointVolume.InputGain(id);
            if (OperatingSystem.IsMacOS()) return MacMicCapture.Gain(id);
            if (OperatingSystem.IsLinux()) return PulseGain(ComputerOutputs.Pactl("list", "sources"), id is { Length: > 0 } ? id : DefaultId());
        }
        catch (Exception) { }
        return null;
    }

    internal static double? LevelOffset(string? id, MicCalibration? calibration) =>
        calibration?.AtUnityGain == true ? -Gain(id) : BelowMaximum(id);

    internal static double? PulseGain(string? sources, string? id)
    {
        bool wanted = false;
        double? volume = null;
        foreach (string raw in (sources ?? string.Empty).Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("Source #", StringComparison.Ordinal))
            {
                if (wanted) break;
            }
            else if (line.StartsWith("Name:", StringComparison.Ordinal)) wanted = line[5..].Trim() == id;
            else if (wanted && line.StartsWith("Volume:", StringComparison.Ordinal)) volume = -PulseBelowMaximum(line);
            else if (wanted && line.StartsWith("Base Volume:", StringComparison.Ordinal)) return volume + (PulseBelowMaximum(line) ?? 0);
        }
        return volume;
    }

    internal static double? PulseBelowMaximum(string? volumeText) =>
        volumeText != null && PulseDb.Match(volumeText) is { Success: true } match &&
        double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double db)
            ? -db
            : null;

    internal static List<(string Id, string Name)> ParsePulseSources(string text)
    {
        var sources = new List<(string Id, string Name)>();
        string? name = null;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("Source #", StringComparison.Ordinal)) name = null;
            else if (line.StartsWith("Name:", StringComparison.Ordinal)) name = line[5..].Trim();
            else if (line.StartsWith("Description:", StringComparison.Ordinal) && name is { Length: > 0 } id)
            {
                if (!id.EndsWith(".monitor", StringComparison.Ordinal))
                {
                    string description = line[12..].Trim();
                    sources.Add((id, description.Length > 0 ? description : id));
                }
                name = null;
            }
        }
        return sources;
    }

    private static List<(string Id, string Name)> LinuxSources() =>
        ComputerOutputs.Pactl("list", "sources") is { } text ? ParsePulseSources(text) : [];
}

[SupportedOSPlatform("windows")]
sealed class WindowsMicCapture : IMicCapture
{
    private readonly LoopbackCapture _capture;
    private readonly SampleRing _ring = new(AudioSamples.RingSize);
    private float[] _mono = new float[4096];

    private WindowsMicCapture(LoopbackCapture capture)
    {
        _capture = capture;
        _capture.Pcm += OnPcm;
    }

    public int SampleRate => _capture.SampleRate;

    internal static WindowsMicCapture? Open(string? id)
    {
        try { return new WindowsMicCapture(new LoopbackCapture(id, input: true)); }
        catch (Exception) { return null; }
    }

    private void OnPcm(byte[] pcm)
    {
        const int frameBytes = LoopbackCapture.Channels * LoopbackCapture.BitsPerSample / 8;
        int frames = pcm.Length / frameBytes;
        if (_mono.Length < frames) _mono = new float[frames];
        for (int f = 0; f < frames; f++)
        {
            int at = f * frameBytes;
            _mono[f] = (pcm[at] | (pcm[at + 1] << 8) | ((sbyte)pcm[at + 2] << 16)) / 8388608f;
        }
        _ring.Push(_mono, _mono, frames);
    }

    public void CopyRecent(float[] destination) => _ring.CopyRecent(destination, AudioChannel.Left);

    public void Dispose()
    {
        _capture.Pcm -= OnPcm;
        _capture.Dispose();
    }
}

sealed class LinuxMicCapture : IMicCapture
{
    private const int Rate = 48000;
    private const int ChunkFrames = 480;
    private readonly Process _process;
    private readonly SampleRing _ring = new(AudioSamples.RingSize);
    private volatile bool _stopped;

    private LinuxMicCapture(Process process)
    {
        _process = process;
        new Thread(ReadLoop) { IsBackground = true, Name = "Microphone capture" }.Start();
    }

    public int SampleRate => Rate;

    internal static LinuxMicCapture? Open(string? id)
    {
        if (!PulseMonitorCapture.Available) return null;
        var start = new ProcessStartInfo("parec")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true
        };
        start.ArgumentList.Add("--device=" + (id is { Length: > 0 } ? id : "@DEFAULT_SOURCE@"));
        start.ArgumentList.Add("--format=float32le");
        start.ArgumentList.Add($"--rate={Rate}");
        start.ArgumentList.Add("--channels=1");
        start.ArgumentList.Add("--latency-msec=20");
        start.ArgumentList.Add("--client-name=Wiim Control");
        start.Environment["LC_ALL"] = "C";
        var process = Process.Start(start);
        if (process == null) return null;
        _ = process.StandardError.ReadToEndAsync();
        return new LinuxMicCapture(process);
    }

    private void ReadLoop()
    {
        var buffer = new byte[ChunkFrames * sizeof(float)];
        var mono = new float[ChunkFrames];
        var stream = _process.StandardOutput.BaseStream;
        int filled = 0;
        try
        {
            while (!_stopped)
            {
                int read = stream.Read(buffer, filled, buffer.Length - filled);
                if (read <= 0) return;
                filled += read;
                int frames = filled / sizeof(float);
                if (frames == 0) continue;
                for (int i = 0; i < frames; i++) mono[i] = BitConverter.ToSingle(buffer, i * sizeof(float));
                _ring.Push(mono, mono, frames);
                int used = frames * sizeof(float);
                Array.Copy(buffer, used, buffer, 0, filled - used);
                filled -= used;
            }
        }
        catch (Exception ex) { ErrorLog.Unexpected("Microphone", ex); }
    }

    public void CopyRecent(float[] destination) => _ring.CopyRecent(destination, AudioChannel.Left);

    public void Dispose()
    {
        _stopped = true;
        try { if (!_process.HasExited) _process.Kill(); } catch (Exception) { }
        _process.Dispose();
    }
}
