using Avalonia.Media.Imaging;

namespace WiimControl;

sealed record AppStream(int Id, string Key, string Name, bool Playing, string Icon);

sealed record AudioApp(string Key, string Name, bool Playing, string Icon);

interface IAppStreamCapture : IDisposable
{
    bool Ended { get; }
}

interface IAppSoundSystem
{
    int SampleRate { get; }
    bool RateChanged => false;
    TimeSpan ScanInterval { get; }
    List<AppStream>? Streams();
    int ParentOf(int stream);
    IAppStreamCapture Open(int stream, Action<float[], int> heard);
    IDisposable? Watch(Action changed);
}

static class AppSounds
{
    private static readonly char[] Separators = ['|', '\t', '\r', '\n'];

    internal static readonly bool Supported =
        OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) || OperatingSystem.IsLinux() && PulseAppSounds.Available;

    internal static IAppSoundSystem System() => OperatingSystem.IsWindows() ? new WindowsAppSounds() : new PulseAppSounds();

    internal static List<AudioApp> Group(IEnumerable<AppStream> streams) =>
        streams.GroupBy(s => s.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new AudioApp(g.Key, g.First().Name, g.Any(s => s.Playing), g.FirstOrDefault(s => s.Icon.Length > 0)?.Icon ?? string.Empty))
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    internal static List<int> WithoutNested(IReadOnlyCollection<int> streams, Func<int, int> parentOf)
    {
        const int deepest = 32;
        var all = streams.ToHashSet();
        return all.Where(stream =>
        {
            int parent = parentOf(stream);
            for (int i = 0; i < deepest && parent > 0; i++)
            {
                if (all.Contains(parent) && parent != stream) return false;
                parent = parentOf(parent);
            }
            return true;
        }).ToList();
    }

    internal static string Save(IEnumerable<AudioApp> apps) =>
        string.Join('|', apps.Select(a => Clean(a.Key) + '\t' + Clean(a.Name)));

    internal static List<AudioApp> Load(string text) =>
        text.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(part => part.Split('\t'))
            .Where(parts => parts[0].Trim().Length > 0)
            .Select(parts => new AudioApp(parts[0].Trim(), parts.Length > 1 && parts[1].Trim() is { Length: > 0 } name ? name : parts[0].Trim(), false, string.Empty))
            .DistinctBy(a => a.Key, StringComparer.OrdinalIgnoreCase).ToList();

    internal static Task<Bitmap?> IconAsync(string icon) => Task.Run(() =>
    {
        try
        {
            if (icon.Length == 0) return null;
            if (OperatingSystem.IsWindows()) return ProgramIcon.Read(icon);
            return PulseAppSounds.IconFile(icon) is { } path ? new Bitmap(path) : null;
        }
        catch (Exception) { return null; }
    });

    private static string Clean(string text) => string.Join(' ', text.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
