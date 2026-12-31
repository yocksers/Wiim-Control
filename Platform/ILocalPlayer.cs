namespace WiimControl;

sealed class LocalNextTrack(Uri? url, byte[]? data, string contentType)
{
    internal Uri? Url { get; } = url;
    internal byte[]? Data { get; } = data;
    internal string ContentType { get; } = contentType;
}

interface ILocalPlayer : IDisposable
{
    event Action? Ended;
    event Action<string>? Failed;
    event Action? StateChanged;
    event Action<LocalNextTrack>? Advanced;

    bool Playing { get; }
    TimeSpan Position { get; }
    TimeSpan Duration { get; }
    double Volume { get; set; }
    bool Muted { get; set; }

    void Open(Uri url);
    void Open(Stream stream, string contentType);
    bool PlaysLiveFrames => false;
    Task<bool> OpenLiveAsync(LiveAudioStream audio, string contentType) => Task.FromResult(false);
    void SetNext(LocalNextTrack? next);
    void Play();
    void Pause();
    void Stop();
    void Seek(TimeSpan position);
}
