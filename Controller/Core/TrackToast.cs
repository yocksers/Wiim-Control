using Avalonia.Media.Imaging;

namespace WiimControl;

sealed partial class WiimController
{
    private static readonly TimeSpan ToastArtworkWait = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ToastLateArtworkWait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ToastArtworkPoll = TimeSpan.FromMilliseconds(150);

    private bool _trackToasts;
    private TrackToastWindow? _trackToast;
    private readonly Dictionary<string, string> _lastTracks = new();

    internal PlayHistory PlayHistory { get; } = new();

    internal bool TrackToasts
    {
        get => _trackToasts;
        set
        {
            _trackToasts = value;
            UpdateNowPlayingInterval();
            SaveConfig();
            if (value) _ = PreviewTrackToastAsync();
        }
    }

    private void UpdateNowPlayingInterval() =>
        _nowPlayingTimer.Interval = _miniPlayerAuto || _trackToasts
            ? FastNowPlayingInterval
            : NowPlayingInterval;

    internal void NoteDeviceStatus(string ip, DeviceStatus? status)
    {
        NoteDeviceInput(ip, status);
        NoteTrack(ip, status);
    }

    private static string TrackKey(DeviceStatus status) => $"{status.Title.Trim()}\n{status.Artist.Trim()}\n{status.Album.Trim()}";

    private void NoteTrack(string ip, DeviceStatus? status)
    {
        if (status == null) return;
        var shown = WithComputerPlayback(ip, status);
        PlayHistory.Note(ip, new PlayedSong(shown.Title, shown.Artist, shown.Album, shown.ArtUrl), DateTime.UtcNow);
        bool playing = shown.IsPlaying && shown.Title.Trim().Length > 0;
        string key = TrackKey(shown);
        bool known = _lastTracks.TryGetValue(ip, out var previous);
        if (known && !playing) return;
        _lastTracks[ip] = key;
        if (!known || previous == key || !_trackToasts || ip != PlaybackTarget) return;
        _ = ShowTrackToastAsync(ip, shown);
    }

    private async Task PreviewTrackToastAsync()
    {
        string target = PlaybackTarget;
        var status = await GetDeviceStatusAsync(target) is { } read ? WithComputerPlayback(target, read) : null;
        if (status is { IsPlaying: true } && status.Title.Trim().Length > 0 && _trackToasts) await ShowTrackToastAsync(target, status);
    }

    private async Task ShowTrackToastAsync(string target, DeviceStatus status)
    {
        string key = TrackKey(status);
        string deviceIp = _deviceIp;
        var started = DateTime.UtcNow;
        var shown = await ToastStatusAsync(status, started + ToastArtworkWait);
        Bitmap? art = null;
        if (shown.ArtUrl.Length > 0)
        {
            var load = GetArtworkAsync(shown.ArtUrl);
            var left = started + ToastArtworkWait - DateTime.UtcNow;
            if (await Task.WhenAny(load, Task.Delay(left > TimeSpan.Zero ? left : TimeSpan.Zero)) == load) art = await load;
        }
        if (!_trackToasts || deviceIp != _deviceIp || _lastTracks.GetValueOrDefault(target) != key) return;

        string source = SourceText(status, target, false);
        string title = TitleText(status, source);
        string device = DeviceNameOf(deviceIp);
        string footer = source.Length > 0 ? $"{device}  ·  {source}" : device;
        if (_trackToast == null)
        {
            _trackToast = new TrackToastWindow();
            _trackToast.VisibilityChanged += MakeRoomForTrackToast;
        }
        _trackToast.ShowTrack(art, title, ArtistText(status, title), footer, _osdCorner, _osdScalePercent / 100.0, () => ShowMiniPlayer(deviceIp));
        if (art == null || shown.ArtUrl == status.ArtUrl) _ = ShowLateToastArtworkAsync(target, key, status, shown.ArtUrl, art != null);
    }

    private DeviceStatus WithToastArtwork(DeviceStatus status) => IsNetworkMode(status.Mode) ? WithOnlineArtwork(status) : status;

    private bool ArtworkStillComing => OnlineArtworkSearching || !_radioArtProbing.IsEmpty;

    private async Task<DeviceStatus> ToastStatusAsync(DeviceStatus status, DateTime until)
    {
        var shown = WithToastArtwork(status);
        while (shown.ArtUrl == status.ArtUrl && ArtworkStillComing && DateTime.UtcNow < until)
        {
            await Task.Delay(ToastArtworkPoll);
            shown = WithToastArtwork(status);
        }
        return shown;
    }

    private async Task ShowLateToastArtworkAsync(string target, string key, DeviceStatus status, string shownUrl, bool hasArt)
    {
        var until = DateTime.UtcNow + ToastLateArtworkWait;
        string url = shownUrl;
        while (DateTime.UtcNow < until)
        {
            if (_trackToast is not { IsVisible: true } || _lastTracks.GetValueOrDefault(target) != key) return;
            bool coming = ArtworkStillComing;
            string found = WithToastArtwork(status).ArtUrl;
            if (found.Length > 0 && (found != shownUrl || !hasArt))
            {
                url = found;
                break;
            }
            if (!coming) return;
            await Task.Delay(ToastArtworkPoll * 2);
        }
        if (url.Length == 0 || (url == shownUrl && hasArt)) return;
        if (await GetArtworkAsync(url) is not { } bitmap) return;
        if (_trackToast is not { IsVisible: true } toast || _lastTracks.GetValueOrDefault(target) != key) return;
        toast.ShowArtwork(bitmap);
    }
}
