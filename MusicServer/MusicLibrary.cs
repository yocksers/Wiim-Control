using System.Text.Json;

namespace WiimControl;

sealed class MusicLibrary(string cachePath) : IDisposable
{
    private static readonly TimeSpan ChangeSettle = TimeSpan.FromSeconds(5);
    private const int CacheFormat = 1;

    private sealed record CacheFile(int Format, DateTime Updated, List<MusicTrack> Tracks);

    private readonly SemaphoreSlim _scanGate = new(1, 1);
    private readonly object _gate = new();
    private readonly List<FileSystemWatcher> _watchers = [];
    private Dictionary<string, MusicTrack>? _known;
    private string? _shown;
    private CancellationTokenSource _stop = new();
    private Timer? _settle;
    private List<string> _folders = [];
    private MusicTitles _titles = MusicTitles.English;
    private int _asked;
    private uint _updateId = (uint)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() & int.MaxValue);

    public event Action? Changed;
    public event Action? StateChanged;

    public MusicCatalog Catalog { get; private set; } = MusicCatalog.Empty;
    public uint UpdateId => _updateId;
    public DateTime? Updated { get; private set; }
    public bool Scanning { get; private set; }
    public (int Done, int All) Progress { get; private set; }
    public HashSet<string> MissingFolders { get; private set; } = [];

    public Task SetFoldersAsync(IEnumerable<string> folders, MusicTitles titles)
    {
        lock (_gate) (_folders, _titles) = ([.. folders], titles);
        Watch();
        return RescanAsync();
    }

    public Task RefreshAsync()
    {
        Watch();
        return RescanAsync();
    }

    private async Task RescanAsync()
    {
        int asked = Interlocked.Increment(ref _asked);
        CancellationToken token;
        lock (_gate) token = _stop.Token;
        try { await _scanGate.WaitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        try
        {
            if (asked != Volatile.Read(ref _asked)) return;
            List<string> folders;
            MusicTitles titles;
            lock (_gate) (folders, titles) = (_folders, _titles);
            (Scanning, Progress) = (true, (0, 0));
            StateChanged?.Invoke();
            await Task.Run(() => Scan(folders, titles, token), token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { ErrorLog.Unexpected("Music folders", ex); }
        finally
        {
            Scanning = false;
            _scanGate.Release();
            StateChanged?.Invoke();
        }
    }

    private void Scan(List<string> folders, MusicTitles titles, CancellationToken token)
    {
        if (_known == null)
        {
            _known = LoadCache();
            var ready = _known.Values.Where(t => folders.Any(f => MusicScanner.IsInside(t.Path, f))).ToList();
            if (ready.Count > 0) Show(new MusicCatalog(ready, folders, titles), string.Empty);
        }
        var scan = MusicScanner.Scan(folders, _known, (done, all) =>
        {
            Progress = (done, all);
            StateChanged?.Invoke();
        }, token);
        var unplugged = _known.Values.Where(t => scan.MissingFolders.Any(f => MusicScanner.IsInside(t.Path, f)));
        var known = scan.Tracks.Concat(unplugged).DistinctBy(t => t.Path).ToDictionary(t => t.Path);
        bool same = known.Count == _known.Count && known.All(k => _known.TryGetValue(k.Key, out var old) && old.Size == k.Value.Size && old.Modified == k.Value.Modified && old.FolderCover == k.Value.FolderCover);
        _known = known;
        MissingFolders = scan.MissingFolders;
        var present = folders.Where(f => !scan.MissingFolders.Contains(f)).ToList();
        string shown = string.Join('\n', present) + '\n' + titles;
        if (!same || shown != _shown) Show(new MusicCatalog(scan.Tracks, present, titles), shown);
        Updated = DateTime.Now;
        if (!same || !File.Exists(cachePath)) SaveCache();
    }

    private void Show(MusicCatalog catalog, string shown)
    {
        _shown = shown;
        Catalog = catalog;
        _updateId++;
        Changed?.Invoke();
    }

    private Dictionary<string, MusicTrack> LoadCache()
    {
        try
        {
            if (!File.Exists(cachePath)) return [];
            using var stream = File.OpenRead(cachePath);
            if (JsonSerializer.Deserialize<CacheFile>(stream) is { Format: CacheFormat, Tracks: { } tracks }) return tracks.DistinctBy(t => t.Path).ToDictionary(t => t.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { }
        return [];
    }

    private void SaveCache()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
            string temp = cachePath + ".tmp";
            using (var stream = File.Create(temp)) JsonSerializer.Serialize(stream, new CacheFile(CacheFormat, DateTime.UtcNow, [.. _known!.Values]));
            File.Move(temp, cachePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorLog.Write("Music folders", ex); }
    }

    private void Watch()
    {
        lock (_gate)
        {
            StopWatching();
            _settle ??= new Timer(_ => _ = RescanAsync());
            foreach (string folder in _folders)
            {
                try
                {
                    if (!Directory.Exists(folder)) continue;
                    var watcher = new FileSystemWatcher(folder)
                    {
                        IncludeSubdirectories = true, InternalBufferSize = 64 * 1024,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
                    };
                    watcher.Created += (_, e) => FileChanged(e.FullPath);
                    watcher.Deleted += (_, _) => Settle();
                    watcher.Renamed += (_, _) => Settle();
                    watcher.Changed += (_, e) =>
                    {
                        if (IsMusicFile(e.FullPath)) Settle();
                    };
                    watcher.Error += (_, _) => Settle();
                    watcher.EnableRaisingEvents = true;
                    _watchers.Add(watcher);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { ErrorLog.Write("Music folders", ex); }
            }
        }
    }

    private static bool IsMusicFile(string path) =>
        MusicScanner.AudioTypes.ContainsKey(Path.GetExtension(path)) || WiimController.ShareCoverNames.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);

    private void FileChanged(string path)
    {
        if (IsMusicFile(path) || Path.GetExtension(path).Length == 0 || Directory.Exists(path)) Settle();
    }

    private void Settle()
    {
        lock (_gate) _settle?.Change(ChangeSettle, Timeout.InfiniteTimeSpan);
    }

    private void StopWatching()
    {
        foreach (var watcher in _watchers) watcher.Dispose();
        _watchers.Clear();
    }

    public void Stop()
    {
        lock (_gate)
        {
            StopWatching();
            _settle?.Dispose();
            _settle = null;
            _stop.Cancel();
            _stop = new CancellationTokenSource();
        }
    }

    public void Dispose()
    {
        Stop();
        lock (_gate) _stop.Cancel();
    }
}
