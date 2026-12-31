using System.Net.Sockets;
using Avalonia.Platform;
using Avalonia.Threading;

namespace WiimControl;

enum MusicFolderAdded { Added, AlreadyThere, NotFound }

sealed partial class WiimController
{
    private const int MusicServerFirstPort = 28470;
    private static readonly TimeSpan MusicAwakeMargin = TimeSpan.FromMinutes(2);

    private bool _musicServerOn;
    private bool _musicServerAwake;
    private string _musicServerName = string.Empty;
    private int _musicServerPort = MusicServerFirstPort;
    private List<string> _musicFolders = [];
    private MusicLibrary? _musicLibrary;
    private MusicFolderServer? _musicServer;
    private DispatcherTimer? _musicAwakeTimer;
    private DateTime _musicAwakeUntil;

    internal event Action? MusicServerChanged;
    internal event Action? MusicLibraryChanged;
    internal event Action? MusicScanChanged;

    internal static string DefaultMusicServerName => "Wiim Control: " + Environment.MachineName.Split('.')[0];

    internal bool MusicServerOn => _musicServerOn;
    internal string? MusicServerProblem { get; private set; }
    internal string MusicServerName => _musicServerName.Length > 0 ? _musicServerName : DefaultMusicServerName;
    internal IReadOnlyList<string> MusicFolders => _musicFolders;
    internal MusicLibrary? MusicLibrary => _musicLibrary;
    internal static string OwnMusicServerUdn { get; } = MusicFolderServer.UdnOf(Environment.MachineName, Environment.UserName);
    internal MediaServer? OwnMusicServer => _musicServer?.AsMediaServer();

    internal bool MusicServerAwake
    {
        get => _musicServerAwake;
        set
        {
            if (_musicServerAwake == value) return;
            _musicServerAwake = value;
            SaveConfig();
            UpdateMusicAwake();
        }
    }

    private void StartMusicServer()
    {
        if (!_musicServerOn || _musicServer != null) return;
        MusicServerProblem = null;
        if (_musicLibrary == null)
        {
            _musicLibrary = new MusicLibrary(Path.Combine(ConfigDirectory, "music.json"));
            _musicLibrary.Changed += () => Dispatcher.UIThread.Post(() =>
            {
                ForgetServerAnswers(OwnMusicServerUdn);
                MusicLibraryChanged?.Invoke();
            });
            _musicLibrary.StateChanged += () => Dispatcher.UIThread.Post(() => MusicScanChanged?.Invoke());
        }
        try
        {
            _musicServer = new MusicFolderServer(_musicLibrary, MusicServerName, AppVersion, MusicServerIcon(), _musicServerPort);
            _musicServer.Playing += track => Dispatcher.UIThread.Post(() => KeepAwakeFor(track));
        }
        catch (SocketException ex)
        {
            ErrorLog.Write("Music server", ex);
            MusicServerProblem = ex.Message;
        }
        _ = ReadMusicFoldersAsync();
        MusicServerChanged?.Invoke();
    }

    private static byte[] MusicServerIcon()
    {
        using var stream = AssetLoader.Open(new Uri("avares://WiimControl/Assets/tray.png"));
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private static MusicTitles MusicServerTitles =>
        new(Loc.T("Folders"), Loc.T("Albums"), Loc.T("Artists"), Loc.T("Genres"), Loc.T("Tracks"));

    private Task ReadMusicFoldersAsync() => _musicLibrary?.SetFoldersAsync(_musicFolders, MusicServerTitles) ?? Task.CompletedTask;

    private void StopMusicServer(bool tell = true)
    {
        _musicServer?.Dispose();
        _musicServer = null;
        _musicLibrary?.Stop();
        _musicAwakeUntil = default;
        UpdateMusicAwake();
        if (tell) MusicServerChanged?.Invoke();
    }

    internal void SetMusicServer(bool on)
    {
        if (_musicServerOn == on) return;
        _musicServerOn = on;
        SaveConfig();
        if (on) StartMusicServer();
        else StopMusicServer();
    }

    internal void SetMusicServerName(string name)
    {
        name = CleanField(name).Trim();
        if (name == DefaultMusicServerName) name = string.Empty;
        if (_musicServerName == name) return;
        _musicServerName = name;
        SaveConfig();
        if (_musicServer == null) return;
        StopMusicServer(tell: false);
        StartMusicServer();
    }

    internal MusicFolderAdded AddMusicFolder(string path)
    {
        if (!Directory.Exists(path)) return MusicFolderAdded.NotFound;
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (_musicFolders.Any(f => MusicScanner.IsInside(path, f))) return MusicFolderAdded.AlreadyThere;
        _musicFolders.RemoveAll(f => MusicScanner.IsInside(f, path));
        _musicFolders.Add(path);
        MusicFoldersEdited();
        return MusicFolderAdded.Added;
    }

    internal void RemoveMusicFolder(string path)
    {
        if (_musicFolders.Remove(path)) MusicFoldersEdited();
    }

    private void MusicFoldersEdited()
    {
        SaveConfig();
        if (_musicServerOn) _ = ReadMusicFoldersAsync();
        MusicScanChanged?.Invoke();
    }

    private void ForgetServerAnswers(string udn)
    {
        _upnpViews.TryRemove(udn, out _);
        _upnpSearchCaps.TryRemove(udn, out _);
        _upnpSortCaps.TryRemove(udn, out _);
    }

    internal List<MediaServer> WithOwnMusicServer(IEnumerable<MediaServer> servers)
    {
        var others = servers.Where(s => s.Udn != OwnMusicServerUdn);
        return OwnMusicServer is { } own ? [own, .. others] : [.. others];
    }

    private void KeepAwakeFor(MusicTrack track)
    {
        var until = DateTime.UtcNow + TimeSpan.FromMilliseconds(track.DurationMs) + MusicAwakeMargin;
        if (until > _musicAwakeUntil) _musicAwakeUntil = until;
        UpdateMusicAwake();
    }

    private void UpdateMusicAwake()
    {
        bool playing = _musicServerAwake && _musicServer != null && DateTime.UtcNow < _musicAwakeUntil;
        ComputerAwake.Keep(playing);
        if (playing)
        {
            _musicAwakeTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background, (_, _) => UpdateMusicAwake());
            _musicAwakeTimer.Start();
        }
        else _musicAwakeTimer?.Stop();
    }

    private void DisposeMusicServer()
    {
        _musicAwakeTimer?.Stop();
        ComputerAwake.Keep(false);
        _musicServer?.Dispose();
        _musicServer = null;
        _musicLibrary?.Dispose();
    }
}
