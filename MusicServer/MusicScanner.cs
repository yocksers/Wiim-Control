using System.Collections.Concurrent;

namespace WiimControl;

sealed record MusicScan(List<MusicTrack> Tracks, HashSet<string> MissingFolders);

static class MusicScanner
{
    private const int Readers = 4;
    private const int ReportEvery = 25;

    internal static readonly Dictionary<string, string> AudioTypes = WiimController.ShareAudioTypes;

    private static readonly EnumerationOptions Everything = new() { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };

    internal static bool IsInside(string path, string folder)
    {
        var compare = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        string root = Path.TrimEndingDirectorySeparator(folder);
        return path.Equals(root, compare) || path.StartsWith(root + (Path.EndsInDirectorySeparator(root) ? string.Empty : Path.DirectorySeparatorChar), compare);
    }

    internal static MusicScan Scan(IReadOnlyList<string> folders, IReadOnlyDictionary<string, MusicTrack> known, Action<int, int>? progress, CancellationToken token)
    {
        var files = new List<(FileInfo File, string Cover)>();
        var missing = new HashSet<string>(StringComparer.Ordinal);
        foreach (string folder in folders)
        {
            if (Directory.Exists(folder)) Collect(new DirectoryInfo(folder), files, token);
            else missing.Add(folder);
        }
        var tracks = new ConcurrentBag<MusicTrack>();
        int done = 0;
        Parallel.ForEach(files.DistinctBy(f => f.File.FullName), new ParallelOptions { MaxDegreeOfParallelism = Readers, CancellationToken = token }, entry =>
        {
            try
            {
                var track = known.TryGetValue(entry.File.FullName, out var old) && old.Size == entry.File.Length && old.Modified == entry.File.LastWriteTimeUtc
                    ? old
                    : MusicFileReader.Read(entry.File);
                tracks.Add(track with { FolderCover = entry.Cover });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            int count = Interlocked.Increment(ref done);
            if (count % ReportEvery == 0) progress?.Invoke(count, files.Count);
        });
        return new MusicScan([.. tracks], missing);
    }

    private static void Collect(DirectoryInfo folder, List<(FileInfo File, string Cover)> files, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        FileInfo[] all;
        DirectoryInfo[] inside;
        try
        {
            all = folder.GetFiles("*", Everything);
            inside = folder.GetDirectories("*", Everything);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        string cover = WiimController.ShareCoverNames
            .Select(name => all.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.FullName)
            .FirstOrDefault(path => path != null) ?? string.Empty;
        files.AddRange(all.Where(f => f.Length > 0 && !f.Name.StartsWith("._", StringComparison.Ordinal) && AudioTypes.ContainsKey(f.Extension)).Select(f => (f, cover)));
        foreach (var next in inside)
            if (next.LinkTarget == null) Collect(next, files, token);
    }
}
