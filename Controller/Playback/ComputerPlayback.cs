using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private const string ComputerArtPrefix = "computer-art:";
    private readonly DispatcherTimer _computerTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private IComputerPlayback? _computerPlayback;
    private ComputerTrack? _computerTrack;
    private string _computerTrackArtUrl = string.Empty;
    private string _computerArtUrl = string.Empty;
    private byte[]? _computerArt;
    private int _computerArtNumber;
    private bool _computerReading;
    private const int MinComputerArtPixels = 64;
    private const int GoodComputerArtPixels = 640;
    private byte[]? _checkedArt;
    private int _checkedArtPixels;
    private string? _computerDefaultOutput;
    private string? _computerProblem;

    internal string? ComputerPlaybackProblem => _computerProblem;

    private void StartComputerPlayback()
    {
        _computerTimer.Tick += async (_, _) => await ReadComputerPlaybackAsync();
        _computerTimer.Start();
    }

    private bool OutputControlsWiim => _outputMonitor?.IsEnabledOutputActive ?? true;

    internal static bool SoundReachesInput(string? input, bool wired, bool outputEnabled) =>
        IsCableInput(input) && outputEnabled && (wired || input == "bluetooth");

    private static bool IsCableInput(string? input) => input is not null and not "wifi" and not "udisk";

    private void OnComputerOutputChanged()
    {
        _ = ReadComputerPlaybackAsync();
        _settingsWindow?.OnComputerPlaybackChanged();
    }

    private async Task ControlOtherPlayerAsync(string action)
    {
        if ((_computerPlayback ??= CreateComputerPlayback()) is not { } reader) return;
        bool reading = _computerReading;
        var accepts = StreamedPlayers();
        await Task.Run(async () =>
        {
            if (!reading && (accepts == null || await reader.ReadAsync(accepts) == null)) await reader.ReadAsync();
            await reader.ControlAsync(action);
        });
    }

    private void StopComputerPlayback()
    {
        _computerTimer.Stop();
        _computerPlayback?.Dispose();
        _computerPlayback = null;
    }

    private static IComputerPlayback? CreateComputerPlayback()
    {
#if WINDOWS
        return new WindowsComputerPlayback();
#else
        if (OperatingSystem.IsLinux()) return new LinuxComputerPlayback();
        if (OperatingSystem.IsMacOS()) return new MacComputerPlayback();
        return null;
#endif
    }

    private async Task ReadComputerPlaybackAsync()
    {
        if (_computerReading) return;
        if (_settingsWindow == null && _miniPlayers.Count == 0 && !_trackToasts)
        {
            SetComputerTrack(null);
            return;
        }
        var accepts = StreamedPlayers();
        bool localCounts = accepts?.Invoke(LocalIp) != false;
        if (LocalPlaying && localCounts)
        {
            SetComputerTrack(LocalComputerTrack());
            return;
        }
        if ((_computerPlayback ??= CreateComputerPlayback()) is not { } reader) return;
        _computerReading = true;
        ComputerTrack? track;
        string? defaultOutput = _computerDefaultOutput;
        try
        {
            if (OperatingSystem.IsWindows()) defaultOutput = await Task.Run(ComputerOutputs.DefaultId);
            track = await Task.Run(() => reader.ReadAsync(accepts));
        }
        catch (Exception) { track = null; }
        finally { _computerReading = false; }
        if (reader.Problem != _computerProblem)
        {
            _computerProblem = reader.Problem;
            _settingsWindow?.OnComputerPlaybackProblem();
        }
        bool outputChanged = !string.Equals(defaultOutput, _computerDefaultOutput, StringComparison.OrdinalIgnoreCase);
        _computerDefaultOutput = defaultOutput;
        if (localCounts && (LocalPlaying || LocalPlayerActive && (track == null || !track.Playing && ShowsLocalTrack))) track = LocalComputerTrack();
        SetComputerTrack(track);
        if (outputChanged) _settingsWindow?.OnComputerPlaybackChanged();
    }

    private void SetComputerTrack(ComputerTrack? track)
    {
        var old = _computerTrack;
        string artUrl = track == null ? string.Empty : ComputerArtUrlFor(track);
        bool changed = (old == null) != (track == null) || old != null && track != null &&
            (old.Key != track.Key || old.Playing != track.Playing || old.DurationMs != track.DurationMs || artUrl != _computerTrackArtUrl ||
             old.Shuffle != track.Shuffle || old.Repeat != track.Repeat ||
             Math.Abs(track.PositionMs - ExpectedPosition(old, track.PositionAt)) > 2000);
        _computerTrack = track;
        _computerTrackArtUrl = artUrl;
        if (changed) _settingsWindow?.OnComputerPlaybackChanged();
    }

    private int ArtPixels(byte[] art)
    {
        if (ReferenceEquals(art, _checkedArt)) return _checkedArtPixels;
        int pixels;
        try
        {
            using var codec = SkiaSharp.SKCodec.Create(new SkiaSharp.SKMemoryStream(art));
            pixels = codec == null ? 0 : Math.Min(codec.Info.Width, codec.Info.Height);
        }
        catch (Exception) { pixels = 0; }
        _checkedArt = art;
        _checkedArtPixels = pixels;
        return pixels;
    }

    private static readonly string[] BrowserApps = ["msedge", "chrome", "brave", "opera", "vivaldi", "firefox", "chromium", "arc"];

    internal static bool IsBrowserApp(string appId) =>
        BrowserApps.Any(name => appId.Contains(name, StringComparison.OrdinalIgnoreCase)) ||
        System.Text.RegularExpressions.Regex.IsMatch(appId, "^[0-9A-Fa-f]{16}$");

    private string ComputerArtUrlFor(ComputerTrack track)
    {
        if (track.ArtUrl.Length > 0) return track.ArtUrl;
        int pixels = track.Art is { } own ? ArtPixels(own) : 0;
        bool browserPicture = pixels >= MinComputerArtPixels && IsBrowserApp(track.Key.Split('\n')[0]);
        if (!browserPicture && pixels < GoodComputerArtPixels && OnlineArtworkFor(track) is { } online) return online;
        if (track.Art is not { } art || pixels < MinComputerArtPixels) return string.Empty;
        if (!ReferenceEquals(art, _computerArt))
        {
            _computerArt = art;
            _computerArtUrl = $"{ComputerArtPrefix}{++_computerArtNumber}";
        }
        return _computerArtUrl;
    }

    private static int ExpectedPosition(ComputerTrack track, DateTime at) =>
        track.PositionMs + (track.Playing ? (int)Math.Max(0, (at - track.PositionAt).TotalMilliseconds) : 0);

    private bool ShowsComputerPlayback(string ip, int mode) => _computerTrack != null && InputFromComputer(ip, mode);

    private bool ControlsComputerPlayback(string ip) =>
        _computerTrack is { } track && (_pcAudioIp == ip && IsStreamed(track) ||
            _lastInputs.TryGetValue(ip, out var input) && SoundReachesInput(input, IsComputerWired(ip), OutputReaches(ip)) && (input != "bluetooth" || IsBluetoothFromThisComputer(ip)));

    internal bool PlaysFromComputer(string ip, int mode) => ShowsComputerPlayback(ip, mode);

    internal bool InputFromComputer(string ip, int mode) => SoundReachesInput(InputOfMode(mode), IsComputerWired(ip), OutputReaches(ip));

    internal string? ComputerSoundSource => _computerDefaultOutput;

    private bool ShowsLocalTrack => LocalPlayerActive && _computerTrack?.Key.StartsWith(LocalIp + '\n', StringComparison.Ordinal) == true;

    private async Task<bool> SeekComputerPlaybackAsync(int seconds)
    {
        if (ShowsLocalTrack)
            return await Dispatcher.UIThread.InvokeAsync(() =>
            {
                LocalSeek(Math.Max(0, seconds));
                _ = ReadComputerPlaybackAsync();
                return true;
            });
        if (_computerPlayback is not { } reader) return false;
        bool ok = await Task.Run(() => reader.SeekAsync(Math.Max(0, seconds) * 1000)).ConfigureAwait(false);
        await Task.Delay(400).ConfigureAwait(false);
        await Dispatcher.UIThread.InvokeAsync(ReadComputerPlaybackAsync);
        return ok;
    }

    private async Task<bool> ControlComputerPlaybackAsync(string action)
    {
        if (ShowsLocalTrack)
            return await Dispatcher.UIThread.InvokeAsync(() =>
            {
                bool done = LocalTransport(action);
                _ = ReadComputerPlaybackAsync();
                return done;
            });
        if (_computerPlayback is not { } reader) return false;
        bool ok = await Task.Run(() => reader.ControlAsync(action)).ConfigureAwait(false);
        await Task.Delay(400).ConfigureAwait(false);
        await Dispatcher.UIThread.InvokeAsync(ReadComputerPlaybackAsync);
        return ok;
    }

    private bool ControlsComputerLoop(string ip) => ControlsComputerPlayback(ip) && _computerTrack is { HasLoop: true } && !ShowsLocalTrack;

    private async Task<bool> SetComputerLoopAsync(int mode)
    {
        if (_computerPlayback is not { } reader || _computerTrack is not { } track) return false;
        var (shuffle, repeat) = ParseLoop(mode);
        await Dispatcher.UIThread.InvokeAsync(() => SetComputerTrack(track with { Shuffle = shuffle, Repeat = repeat }));
        bool ok = await Task.Run(() => reader.SetLoopAsync(shuffle, repeat)).ConfigureAwait(false);
        await Task.Delay(400).ConfigureAwait(false);
        await Dispatcher.UIThread.InvokeAsync(ReadComputerPlaybackAsync);
        return ok;
    }

    private ComputerTrack? ComputerTrackShownOn(string ip, DeviceStatus status)
    {
        if (!(status.StreamFromComputer || ShowsComputerPlayback(ip, status.Mode)) || _computerTrack is not { } track) return null;
        if (status.StreamFromComputer && !IsStreamed(track)) return null;
        if (InputOfMode(status.Mode) == "bluetooth" && !ThisComputer.Names.Contains(status.BluetoothName, StringComparer.OrdinalIgnoreCase)) return null;
        return track;
    }

    internal string? ComputerAppShownOn(string ip, DeviceStatus status)
    {
        if (ComputerTrackShownOn(ip, status) is not { } track) return null;
        string app = track.Key.Split('\n')[0];
        return app == LocalIp ? null : app;
    }

    internal DeviceStatus WithComputerPlayback(string ip, DeviceStatus status)
    {
        if (ComputerTrackShownOn(ip, status) is not { } track) return status;
        return status with
        {
            PlayState = track.Playing ? "play" : "pause", Title = track.Title, Artist = track.Artist, Album = track.Album,
            ArtUrl = _computerTrackArtUrl, PositionMs = track.PositionMs, DurationMs = track.DurationMs, PositionAt = track.PositionAt,
            Loop = track.HasLoop ? LoopMode(track.Shuffle!.Value, track.Repeat!.Value) : status.Loop, LoopFromComputer = track.HasLoop
        };
    }

    private async Task<byte[]> ArtworkBytesAsync(string url)
    {
        if (url.StartsWith(ComputerArtPrefix, StringComparison.Ordinal))
            return url == _computerArtUrl && _computerArt is { } art ? art : throw new InvalidOperationException("The computer's artwork has changed.");
        if (url.StartsWith(LocalArtPrefix, StringComparison.Ordinal))
            return LocalArtBytes(url) ?? throw new InvalidOperationException("The track's artwork has changed.");
        if (IsShareUrl(url))
            return await ReadShareFileAsync(url).ConfigureAwait(false) ?? throw new IOException("The shared folder didn't send the cover.");
        var bytes = await HttpFor(url).GetByteArrayAsync(url).ConfigureAwait(false);
        return LooksLikeJson(bytes) ? await StationArtworkBytesAsync(url, bytes).ConfigureAwait(false) : bytes;
    }
}
