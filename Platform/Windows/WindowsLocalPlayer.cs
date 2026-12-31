#if WINDOWS
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Playback;

namespace WiimControl;

sealed class WindowsLocalPlayer : ILocalPlayer
{
    private readonly MediaPlayer _player = new() { AutoPlay = false, AudioCategory = MediaPlayerAudioCategory.Media };
    private readonly object _gate = new();
    private IMediaPlaybackSource? _source;
    private MediaPlaybackItem? _nextItem;
    private LocalNextTrack? _next;

    public event Action? Ended;
    public event Action<string>? Failed;
    public event Action? StateChanged;
    public event Action<LocalNextTrack>? Advanced;

    public WindowsLocalPlayer()
    {
        _player.CommandManager.IsEnabled = false;
        _player.MediaEnded += (_, _) => Ended?.Invoke();
        _player.MediaFailed += (_, e) => OnFailed(e);
        _player.MediaOpened += (_, _) => StateChanged?.Invoke();
        _player.PlaybackSession.PlaybackStateChanged += (_, _) => StateChanged?.Invoke();
    }

    private void OnFailed(MediaPlayerFailedEventArgs e)
    {
        if (_source is not MediaPlaybackList) Failed?.Invoke(Describe(e.Error, e.ErrorMessage));
    }

    private static string Describe(MediaPlayerError error, string? details) => error switch
    {
        MediaPlayerError.NetworkError => "the music server didn't send the file",
        MediaPlayerError.DecodingError => "Windows can't decode this file",
        MediaPlayerError.SourceNotSupported => "Windows can't open this file, or doesn't support its format",
        MediaPlayerError.Aborted => "playback was stopped",
        _ => details is { Length: > 0 } message ? message : "unknown error"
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

    public void Open(Uri url) => OpenList(MediaSource.CreateFromUri(url));

    public void Open(Stream stream, string contentType) => OpenList(MediaSource.CreateFromStream(stream.AsRandomAccessStream(), contentType));

    private void OpenList(MediaSource source)
    {
        var list = new MediaPlaybackList();
        list.Items.Add(new MediaPlaybackItem(source));
        list.CurrentItemChanged += OnItemChanged;
        list.ItemFailed += OnItemFailed;
        SetSource(list);
    }

    public void SetNext(LocalNextTrack? next)
    {
        lock (_gate)
        {
            if (_source is not MediaPlaybackList list) return;
            if (_nextItem is { } waiting)
            {
                (_nextItem, _next) = (null, null);
                Drop(list, waiting);
            }
            if (next == null) return;
            var source = next.Url != null
                ? MediaSource.CreateFromUri(next.Url)
                : MediaSource.CreateFromStream(new MemoryStream(next.Data ?? [], writable: false).AsRandomAccessStream(), next.ContentType);
            (_nextItem, _next) = (new MediaPlaybackItem(source), next);
            list.Items.Add(_nextItem);
        }
    }

    private void OnItemChanged(MediaPlaybackList list, CurrentMediaPlaybackItemChangedEventArgs e)
    {
        LocalNextTrack? arrived;
        lock (_gate)
        {
            if (!ReferenceEquals(list, _source) || e.OldItem == null || e.NewItem == null) return;
            arrived = _nextItem != null && Equals(e.NewItem, _nextItem) ? _next : null;
            if (arrived != null) (_nextItem, _next) = (null, null);
            var old = e.OldItem;
            Task.Run(() => { lock (_gate) { Drop(list, old); } });
        }
        if (arrived != null) Advanced?.Invoke(arrived);
        else Ended?.Invoke();
    }

    private void OnItemFailed(MediaPlaybackList list, MediaPlaybackItemFailedEventArgs e)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(list, _source)) return;
            if (_nextItem != null && Equals(e.Item, _nextItem))
            {
                (_nextItem, _next) = (null, null);
                Drop(list, e.Item);
                return;
            }
        }
        Failed?.Invoke(e.Error.ErrorCode switch
        {
            MediaPlaybackItemErrorCode.NetworkError => Describe(MediaPlayerError.NetworkError, null),
            MediaPlaybackItemErrorCode.DecodeError => Describe(MediaPlayerError.DecodingError, null),
            MediaPlaybackItemErrorCode.SourceNotSupportedError => Describe(MediaPlayerError.SourceNotSupported, null),
            MediaPlaybackItemErrorCode.Aborted => Describe(MediaPlayerError.Aborted, null),
            _ => Describe(MediaPlayerError.Unknown, e.Error.ExtendedError?.Message)
        });
    }

    private static void Drop(MediaPlaybackList list, MediaPlaybackItem item)
    {
        list.Items.Remove(item);
        item.Source.Dispose();
    }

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

    private void SetSource(IMediaPlaybackSource? source)
    {
        lock (_gate)
        {
            var old = _source;
            (_nextItem, _next) = (null, null);
            _source = source;
            _player.Source = source;
            if (old is MediaSource single) single.Dispose();
            if (old is not MediaPlaybackList list) return;
            list.CurrentItemChanged -= OnItemChanged;
            list.ItemFailed -= OnItemFailed;
            foreach (var item in list.Items.ToList()) item.Source.Dispose();
        }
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
