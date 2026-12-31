using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace WiimControl;

[SupportedOSPlatform("windows")]
sealed class WindowsAppSounds : IAppSoundSystem
{
    private const string WebViewKey = "msedgewebview2.exe";
    private const int QueryLimited = 0x1000;
    private const int LongestPath = 1024;
    private const int DeepestHost = 8;
    private const int UsualRate = 48000;
    private const int LowestRate = 44100;
    private const int HighestRate = 192000;
    private static readonly TimeSpan RateCheckInterval = TimeSpan.FromSeconds(2);

    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(int access, bool inherit, int processId);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(IntPtr process, int flags, StringBuilder path, ref int size);
    [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(IntPtr process, out long created, out long exited, out long kernel, out long user);
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(IntPtr process, int kind, out BasicInformation information, int size, IntPtr returned);

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInformation
    {
        public IntPtr ExitStatus;
        public IntPtr Environment;
        public IntPtr Affinity;
        public IntPtr Priority;
        public IntPtr ProcessId;
        public IntPtr ParentId;
    }

    private sealed record ProcessFacts(string Path, int Parent, long Started);

    private readonly Stopwatch _rateChecked = Stopwatch.StartNew();
    private int? _rate;
    private readonly Dictionary<int, ProcessFacts> _facts = [];
    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);

    public int SampleRate => _rate ??= StreamRate(LoopbackCapture.OutputRate());

    public bool RateChanged
    {
        get
        {
            if (_rateChecked.Elapsed < RateCheckInterval) return false;
            _rateChecked.Restart();
            return LoopbackCapture.OutputRate() is { } now && StreamRate(now) != SampleRate;
        }
    }

    internal static int StreamRate(int? outputRate)
    {
        if (outputRate is not >= LowestRate) return UsualRate;
        int rate = outputRate.Value;
        while (rate > HighestRate) rate /= 2;
        return rate;
    }

    public TimeSpan ScanInterval { get; } = TimeSpan.FromMilliseconds(500);

    public List<AppStream> Streams()
    {
        var found = new List<AppStream>();
        var sessions = AudioSessions.Sessions();
        foreach (int gone in _facts.Keys.Where(id => sessions.All(s => s.ProcessId != id)).ToList()) _facts.Remove(gone);
        foreach (var session in sessions.Where(s => s.ProcessId != 0).GroupBy(s => (int)s.ProcessId))
        {
            if (Facts(session.Key) is not { Path.Length: > 0 }) continue;
            string path = HostPath(session.Key);
            found.Add(new AppStream(session.Key, Path.GetFileName(path).ToLowerInvariant(), NameOf(path), session.Any(s => s.Active), path));
        }
        return found;
    }

    private string HostPath(int processId)
    {
        string own = Facts(processId)!.Path, path = own;
        for (int i = 0; i < DeepestHost && Path.GetFileName(path).Equals(WebViewKey, StringComparison.OrdinalIgnoreCase); i++)
        {
            processId = ParentOf(processId);
            if (processId <= 0 || Facts(processId) is not { Path.Length: > 0 } host) return own;
            path = host.Path;
        }
        return path;
    }

    private string NameOf(string path)
    {
        if (_names.TryGetValue(path, out var known)) return known;
        if (Path.GetFileNameWithoutExtension(path).Equals(nameof(WiimControl), StringComparison.OrdinalIgnoreCase)) return "Wiim Control";
        string name = string.Empty;
        try { name = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() ?? string.Empty; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return _names[path] = name.Length > 0 ? name : Path.GetFileNameWithoutExtension(path);
    }

    public int ParentOf(int stream) =>
        Facts(stream) is { Parent: > 0 } child && Facts(child.Parent) is { } parent && parent.Started <= child.Started ? child.Parent : 0;

    private ProcessFacts? Facts(int processId)
    {
        if (_facts.TryGetValue(processId, out var known)) return known;
        IntPtr process = OpenProcess(QueryLimited, false, processId);
        if (process == IntPtr.Zero) return null;
        try
        {
            int size = LongestPath;
            var path = new StringBuilder(size);
            if (!QueryFullProcessImageNameW(process, 0, path, ref size)) path.Clear();
            GetProcessTimes(process, out long started, out _, out _, out _);
            int parent = NtQueryInformationProcess(process, 0, out var information, Marshal.SizeOf<BasicInformation>(), IntPtr.Zero) == 0 ? (int)information.ParentId : 0;
            return _facts[processId] = new ProcessFacts(path.ToString(), parent, started);
        }
        finally { CloseHandle(process); }
    }

    public IAppStreamCapture Open(int stream, Action<float[], int> heard) => new ProcessSoundCapture(stream, SampleRate, heard);

    public IDisposable? Watch(Action changed) => null;
}
