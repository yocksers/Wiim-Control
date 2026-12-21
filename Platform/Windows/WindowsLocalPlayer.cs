#if WINDOWS
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Playback;

namespace WiimControl;

sealed class WindowsLocalPlayer : ILocalPlayer
{
    private readonly MediaPlayer _player = new() { AutoPlay = false, AudioCategory = MediaPlayerAudioCategory.Media };
    private MediaSource? _source;

    public event Action? Ended;
    public event Action<string>? Failed;
    public event Action? StateChanged;

    public WindowsLocalPlayer()
    {
        _player.CommandManager.IsEnabled = false;
        _player.MediaEnded += (_, _) => Ended?.Invoke();
        _player.MediaFailed += (_, e) => Failed?.Invoke(Describe(e));
        _player.MediaOpened += (_, _) => StateChanged?.Invoke();
        _player.PlaybackSession.PlaybackStateChanged += (_, _) => StateChanged?.Invoke();
    }

    private static string Describe(MediaPlayerFailedEventArgs e) => e.Error switch
    {
        MediaPlayerError.NetworkError => "the music server didn't send the file",
        MediaPlayerError.DecodingError => "Windows can't decode this file",
        MediaPlayerError.SourceNotSupported => "Windows can't open this file, or doesn't support its format",
        MediaPlayerError.Aborted => "playback was stopped",
        _ => e.ErrorMessage is { Length: > 0 } message ? message : "unknown error"
    };

    public bool Playing => _source != null && _player.PlaybackSession.PlaybackState is MediaPlaybackState.Playing or MediaPlaybackState.Opening
        or MediaPlaybackState.Buffering;

    public TimeSpan Position => _source == null ? TimeSpan.Zero : _player.PlaybackSession.Position;

    public TimeSpan Duration => _source == null ? TimeSpan.Zero : _player.PlaybackSession.NaturalDuration;

    public double Volume
    {
        get => _player.Volume;
        set => _player.Volume = Math.Clamp(value, 0, 1);
    }

    public bool Muted
    {
        get => _player.IsMuted;
        set => _player.IsMuted = value;
    }

    public void Open(Uri url) => SetSource(MediaSource.CreateFromUri(url));

    public void Open(Stream stream, string contentType) => SetSource(MediaSource.CreateFromStream(stream.AsRandomAccessStream(), contentType));

    public bool PlaysLiveFrames => true;

    public async Task<bool> OpenLiveAsync(LiveAudioStream audio, string contentType)
    {
        if (!AudioFrameReader.Handles(contentType, out bool aac)) return false;
        var reader = new AudioFrameReader(audio, aac);
        if (await reader.NextAsync() is not { } first) return false;
        var properties = aac
            ? AudioEncodingProperties.CreateAacAdts((uint)first.SampleRate, (uint)first.Channels, (uint)first.Bitrate)
            : AudioEncodingProperties.CreateMp3((uint)first.SampleRate, (uint)first.Channels, (uint)first.Bitrate);
        var stream = new MediaStreamSource(new AudioStreamDescriptor(properties)) { CanSeek = false, BufferTime = TimeSpan.Zero };
        AudioFrame? waiting = first;
        long played = 0;
        stream.SampleRequested += async (_, e) =>
        {
            var deferral = e.Request.GetDeferral();
            try
            {
                var frame = waiting ?? await reader.NextAsync();
                waiting = null;
                if (frame == null) return;
                var sample = MediaStreamSample.CreateFromBuffer(frame.Data.AsBuffer(), TimeSpan.FromSeconds((double)played / frame.SampleRate));
                sample.Duration = TimeSpan.FromSeconds((double)frame.Samples / frame.SampleRate);
                played += frame.Samples;
                e.Request.Sample = sample;
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException) { }
            finally
            {
                deferral.Complete();
            }
        };
        SetSource(MediaSource.CreateFromMediaStreamSource(stream));
        return true;
    }

    private void SetSource(MediaSource? source)
    {
        var old = _source;
        _source = source;
        _player.Source = source;
        old?.Dispose();
    }

    public void Play() => _player.Play();

    public void Pause() => _player.Pause();

    public void Stop()
    {
        _player.Pause();
        SetSource(null);
        StateChanged?.Invoke();
    }

    public void Seek(TimeSpan position)
    {
        if (_source != null && _player.PlaybackSession.CanSeek) _player.PlaybackSession.Position = position;
    }

    public void Dispose()
    {
        SetSource(null);
        _player.Dispose();
    }
}
#endif
