using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private RadioStation? _localStation;
    private RadioRelay? _localRelay;
    private string _localRadioTitle = string.Empty;
    private bool _localRadioPaused;
    private DateTime _localRadioOpened = DateTime.MinValue;
    private static readonly TimeSpan LocalRadioTitleWait = TimeSpan.FromSeconds(10);

    internal bool RadioOnComputer { get; set; }

    private bool LocalRadio => _localStation != null && LocalNowPlaying != null;

    internal bool PlayStationLocally(RadioStation station)
    {
        var track = new QueueTrack(station.Url, station.Name, string.Empty, string.Empty, station.ArtUrl, TimeSpan.Zero, string.Empty);
        if (!StartLocalQueue([track], 0, station)) return false;
        _ = RadioDirectory.CountClickAsync(station.Uuid);
        return true;
    }

    private async Task<bool> OpenLocalRadioAsync(ILocalPlayer player, QueueTrack track, int load)
    {
        StopLocalRelay();
        _localRadioPaused = false;
        _localRadioTitle = string.Empty;
        if (!Uri.TryCreate(track.Url, UriKind.Absolute, out var url)) throw new UriFormatException("The station address isn't valid");
        var (relay, direct) = await RadioRelay.StartAsync(url);
        if (load != _localLoad)
        {
            relay?.Dispose();
            return false;
        }
        if (relay != null)
        {
            _localRelay = relay;
            _localRadioOpened = DateTime.UtcNow;
            DispatcherTimer.RunOnce(() =>
            {
                if (ReferenceEquals(_localRelay, relay) && _localRadioTitle.Length == 0) NotifyLocalPlayer();
            }, LocalRadioTitleWait);
            relay.TitleChanged += title => Dispatcher.UIThread.Post(() =>
            {
                if (ReferenceEquals(_localRelay, relay)) SetLocalRadioTitle(title);
            });
            if (!player.PlaysLiveFrames || !await OpenLiveFramesAsync(player, relay, load)) player.Open(relay.Address);
            if (load != _localLoad) return false;
        }
        else player.Open(direct);
        return true;
    }

    private const long LocalRadioPreBufferBytes = 64 * 1024;
    private static readonly TimeSpan LocalRadioPreBufferWait = TimeSpan.FromSeconds(3);

    private async Task<bool> OpenLiveFramesAsync(ILocalPlayer player, RadioRelay relay, int load)
    {
        if (!AudioFrameReader.Handles(relay.ContentType, out _)) return false;
        var audio = relay.OpenAudio();
        await audio.WaitBufferedAsync(LocalRadioPreBufferBytes, LocalRadioPreBufferWait);
        if (load != _localLoad || !ReferenceEquals(_localRelay, relay))
        {
            audio.Dispose();
            return true;
        }
        if (await player.OpenLiveAsync(audio, relay.ContentType)) return true;
        audio.Dispose();
        return false;
    }

    private void SetLocalRadioTitle(string title)
    {
        if (title == _localRadioTitle) return;
        _localRadioTitle = title;
        NotifyLocalPlayer();
    }

    private void StopLocalRelay()
    {
        _localRelay?.Dispose();
        _localRelay = null;
    }

    private bool PauseLocalRadio(ILocalPlayer player)
    {
        if (!LocalRadio || _localStopped) return false;
        if (player.Playing)
        {
            _localLoad++;
            _localRadioPaused = true;
            player.Stop();
            StopLocalRelay();
            NotifyLocalPlayer();
        }
        else
        {
            _localFailures = 0;
            _ = LoadLocalTrackAsync();
        }
        return true;
    }

    private DeviceStatus LocalRadioStatus(RadioStation station, string state)
    {
        string heard = _localRadioTitle;
        var song = heard.Length > 0 && !IsStationBlurb(heard, string.Empty) ? RadioSong(heard, string.Empty) : null;
        string title = song?.Title ?? (heard.Length > 0 ? heard : station.Name);
        string artist = song is { } found ? RadioArtist(found.Artist) : heard.Length > 0 ? station.Name : string.Empty;
        bool waitingForTitle = heard.Length == 0 && _localRelay != null && DateTime.UtcNow - _localRadioOpened < LocalRadioTitleWait;
        return new DeviceStatus(new DeviceVolume(_localVolume, _localMuted), state, LocalMode, title, artist, song != null ? InternetRadioAlbum : string.Empty,
            waitingForTitle ? string.Empty : station.ArtUrl, 0, 0, LoopMode(_localShuffle, _localRepeat), LocalPositionMs, 0, SourceLabel: LocalName)
        {
            StationName = station.Name
        };
    }
}
