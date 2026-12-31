using System.Diagnostics;

namespace WiimControl;

sealed class AppSoundCapture : IPcAudioCapture
{
    private const int MixMs = 10;
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan StopWait = TimeSpan.FromSeconds(2);

    private readonly IAppSoundSystem _system;
    private readonly HashSet<string> _keys;
    private readonly AppSoundMixer _mixer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _changed = new(0, 1);
    private readonly Dictionary<int, Source> _sources = [];
    private readonly Dictionary<int, TimeSpan> _failed = [];
    private readonly Task _scanning;

    private sealed record Source(IAppStreamCapture Capture, AppSoundMixer.Input Input, TimeSpan Opened);

    public int SampleRate => _system.SampleRate;
    public event Action<byte[]>? Pcm;
    public event Action? Stopped;

    internal int OpenStreams => _mixer.InputCount;

    public AppSoundCapture(IAppSoundSystem system, IEnumerable<string> keys)
    {
        _system = system;
        _keys = new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase);
        _mixer = new AppSoundMixer(system.SampleRate);
        _scanning = Task.Run(ScanAsync);
        new Thread(MixLoop) { IsBackground = true, Name = "App sound mixer" }.Start();
    }

    private void MixLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            Thread.Sleep(MixMs);
            if (_mixer.Mix(_clock.Elapsed) is { } pcm) Pcm?.Invoke(pcm);
        }
    }

    private void Changed()
    {
        try { _changed.Release(); }
        catch (Exception ex) when (ex is SemaphoreFullException or ObjectDisposedException) { }
    }

    private async Task ScanAsync()
    {
        using var watch = _system.Watch(Changed);
        try
        {
            while (true)
            {
                try
                {
                    if (_system.RateChanged)
                    {
                        Stopped?.Invoke();
                        return;
                    }
                    Scan();
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { ErrorLog.Unexpected("App sound", ex); }
                var scanned = _clock.Elapsed;
                while (!await _changed.WaitAsync(CheckInterval < _system.ScanInterval ? CheckInterval : _system.ScanInterval, _stop.Token).ConfigureAwait(false))
                    if (_clock.Elapsed - scanned >= _system.ScanInterval || NeedsScan()) break;
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            foreach (int id in _sources.Keys.ToList()) Close(id);
        }
    }

    private bool NeedsScan() =>
        _sources.Values.Any(s => s.Capture.Ended) || _failed.Values.Any(at => _clock.Elapsed - at >= RetryAfter);

    private void Scan()
    {
        if (_system.Streams() is not { } streams) return;
        var chosen = streams.Where(s => _keys.Contains(s.Key)).Select(s => s.Id).ToHashSet();
        var wanted = AppSounds.WithoutNested(chosen, _system.ParentOf);
        foreach (int id in _sources.Keys.Where(id => !wanted.Contains(id) || _sources[id].Capture.Ended).ToList()) Close(id);
        foreach (int id in _failed.Keys.Where(id => !wanted.Contains(id)).ToList()) _failed.Remove(id);
        foreach (int id in wanted)
        {
            if (_stop.IsCancellationRequested) return;
            if (_sources.ContainsKey(id) || _failed.TryGetValue(id, out var at) && _clock.Elapsed - at < RetryAfter) continue;
            Open(id);
        }
    }

    private void Open(int id)
    {
        var input = _mixer.Add();
        try
        {
            var capture = _system.Open(id, (samples, count) => _mixer.Write(input, samples.AsSpan(0, count), _clock.Elapsed));
            _sources[id] = new Source(capture, input, _clock.Elapsed);
            _failed.Remove(id);
        }
        catch (Exception ex)
        {
            _mixer.Remove(input);
            if (!_failed.ContainsKey(id)) ErrorLog.Unexpected("App sound", ex);
            _failed[id] = _clock.Elapsed;
        }
    }

    private void Close(int id)
    {
        if (!_sources.Remove(id, out var source)) return;
        if (source.Capture.Ended && _clock.Elapsed - source.Opened < RetryAfter) _failed[id] = _clock.Elapsed;
        source.Capture.Dispose();
        _mixer.Remove(source.Input);
    }

    public void Dispose()
    {
        if (_stop.IsCancellationRequested) return;
        _stop.Cancel();
        _scanning.Wait(StopWait);
    }
}
