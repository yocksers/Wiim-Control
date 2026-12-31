using System.Diagnostics;
using System.Globalization;

namespace WiimControl;

sealed class PulseAppSounds : IAppSoundSystem
{
    private const int Rate = 48000;
    private const string AlsaPrefix = "ALSA plug-in [";
    private static readonly string[] IconFolders =
    [
        "/usr/share/icons/hicolor", "/usr/local/share/icons/hicolor", "/var/lib/flatpak/exports/share/icons/hicolor",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/icons/hicolor"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/flatpak/exports/share/icons/hicolor")
    ];
    private static readonly string[] IconSizes = ["64x64", "48x48", "128x128", "96x96", "256x256", "32x32", "512x512"];

    internal static bool Available => PulseMonitorCapture.Available && PulseMonitorCapture.FindOnPath("pactl") != null;

    public int SampleRate => Rate;
    public TimeSpan ScanInterval { get; } = TimeSpan.FromSeconds(10);

    public List<AppStream>? Streams() => ComputerOutputs.Pactl("list", "sink-inputs") is { } text ? Parse(text) : null;

    public int ParentOf(int stream) => 0;

    internal static List<AppStream> Parse(string text)
    {
        var streams = new List<AppStream>();
        int id = -1;
        bool playing = true;
        var properties = new Dictionary<string, string>();
        void Finish()
        {
            if (id >= 0 && StreamOf(id, playing, properties) is { } stream) streams.Add(stream);
            properties.Clear();
            playing = true;
        }
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("Sink Input #", StringComparison.Ordinal))
            {
                Finish();
                id = int.TryParse(line[12..], NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : -1;
            }
            else if (line.StartsWith("Corked:", StringComparison.Ordinal)) playing = !line.EndsWith("yes", StringComparison.Ordinal);
            else if (line.IndexOf(" = \"", StringComparison.Ordinal) is > 0 and var at && line.EndsWith('"') && line.Length > at + 4)
                properties[line[..at]] = line[(at + 4)..^1];
        }
        Finish();
        return streams;
    }

    private static AppStream? StreamOf(int id, bool playing, Dictionary<string, string> properties)
    {
        string Value(string key) => properties.GetValueOrDefault(key, string.Empty).Trim();
        string name = Value("application.name"), binary = Path.GetFileName(Value("application.process.binary"));
        if (name.StartsWith(AlsaPrefix, StringComparison.Ordinal)) name = name[AlsaPrefix.Length..].TrimEnd(']');
        if (binary.StartsWith("wine", StringComparison.OrdinalIgnoreCase) && name.Length > 0) binary = name;
        if (name.Length == 0) name = binary;
        if (name.Length == 0) return null;
        string icon = Value("application.icon_name");
        return new AppStream(id, (binary.Length > 0 ? binary : name).ToLowerInvariant(), name, playing, icon.Length > 0 ? icon : binary);
    }

    internal static string? IconFile(string icon)
    {
        if (icon.Length == 0) return null;
        if (Path.IsPathRooted(icon)) return File.Exists(icon) ? icon : null;
        string file = Path.GetFileName(icon) + ".png";
        return IconFolders.SelectMany(folder => IconSizes.Select(size => Path.Combine(folder, size, "apps", file)))
            .Append(Path.Combine("/usr/share/pixmaps", file)).FirstOrDefault(File.Exists);
    }

    public IAppStreamCapture Open(int stream, Action<float[], int> heard) => new StreamCapture(stream, heard);

    public IDisposable? Watch(Action changed) => new Watcher(changed);

    private static Process Start(string program, params string[] arguments)
    {
        var info = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        info.Environment["LC_ALL"] = "C";
        var process = Process.Start(info) ?? throw new InvalidOperationException($"{program} didn't start.");
        _ = process.StandardError.ReadToEndAsync();
        return process;
    }

    private static void End(Process process)
    {
        try { if (!process.HasExited) process.Kill(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        process.Dispose();
    }

    private sealed class StreamCapture : IAppStreamCapture
    {
        private const int ChunkSamples = Rate / 100 * AppSoundMixer.Channels;
        private readonly Process _process;
        private readonly Action<float[], int> _heard;
        private volatile bool _ended;

        public bool Ended => _ended;

        internal StreamCapture(int stream, Action<float[], int> heard)
        {
            _heard = heard;
            _process = Start("parec", $"--monitor-stream={stream}", "--format=float32le", $"--rate={Rate}", "--channels=2", "--latency-msec=20", "--client-name=Wiim Control");
            new Thread(Read) { IsBackground = true, Name = "App sound capture" }.Start();
        }

        private void Read()
        {
            var bytes = new byte[ChunkSamples * sizeof(float)];
            var samples = new float[ChunkSamples];
            try
            {
                var stream = _process.StandardOutput.BaseStream;
                while (true)
                {
                    stream.ReadExactly(bytes);
                    Buffer.BlockCopy(bytes, 0, samples, 0, bytes.Length);
                    _heard(samples, samples.Length);
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }
            finally { _ended = true; }
        }

        public void Dispose() => End(_process);
    }

    private sealed class Watcher : IDisposable
    {
        private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(10);
        private readonly CancellationTokenSource _stop = new();
        private readonly Action _changed;

        internal Watcher(Action changed)
        {
            _changed = changed;
            _ = Task.Run(FollowAsync);
        }

        private async Task FollowAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                Process? process = null;
                try
                {
                    process = Start("pactl", "subscribe");
                    while (await process.StandardOutput.ReadLineAsync(_stop.Token).ConfigureAwait(false) is { } line)
                        if (line.Contains(" on sink-input #", StringComparison.Ordinal)) _changed();
                    await Task.Delay(ReconnectDelay, _stop.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    await Task.Delay(ReconnectDelay).ConfigureAwait(false);
                }
                finally
                {
                    if (process != null) End(process);
                }
            }
        }

        public void Dispose() => _stop.Cancel();
    }
}
