using System.Diagnostics;

namespace WiimControl;

sealed class StreamDelayKeeper
{
    internal static readonly TimeSpan UsualDelay = TimeSpan.FromMilliseconds(750);
    internal static readonly TimeSpan BlindSkip = TimeSpan.FromMilliseconds(1200);
    internal static readonly TimeSpan BlindAfter = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan MostDelay = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan Raise = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan Believable = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan CloseEnough = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan TooFar = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan SoonAgain = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan SampleWait = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan CheckWait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(500);
    private const int Samples = 5;
    private const int MostMisses = 2;

    internal readonly record struct Step(TimeSpan Wait, TimeSpan Skip);

    private readonly List<TimeSpan> _samples = [];
    private TimeSpan _target = UsualDelay;
    private TimeSpan? _blindSince;
    private TimeSpan? _lastSkip;
    private TimeSpan? _expected;
    private bool _measuring = true;
    private bool _blindSkipped;
    private int _misses;

    internal TimeSpan Target => _target;
    internal bool GaveUp { get; private set; }

    internal void Restart()
    {
        _measuring = true;
        _blindSkipped = GaveUp = false;
        _blindSince = _lastSkip = _expected = null;
        _samples.Clear();
        _misses = 0;
    }

    internal Step Next(TimeSpan? delay, TimeSpan now)
    {
        if (GaveUp) return new Step(CheckWait, TimeSpan.Zero);
        if (delay is not { } measured || measured < TimeSpan.Zero || measured > Believable) return Blind(now);
        _blindSince = null;
        if (!_measuring)
        {
            if (measured - _target <= TooFar) return new Step(CheckWait, TimeSpan.Zero);
            _measuring = true;
        }
        _samples.Add(measured);
        if (_samples.Count < Samples) return new Step(SampleWait, TimeSpan.Zero);
        var typical = _samples.Order().ElementAt(Samples / 2);
        _samples.Clear();
        return Decide(typical, now);
    }

    private Step Decide(TimeSpan typical, TimeSpan now)
    {
        if (_expected is { } expected && typical - expected > TooFar && _lastSkip is { } just && now - just < CheckWait * 2)
        {
            if (++_misses >= MostMisses)
            {
                GaveUp = true;
                return new Step(CheckWait, TimeSpan.Zero);
            }
        }
        else _misses = 0;
        _expected = null;
        var tolerance = _lastSkip == null ? CloseEnough : TooFar;
        _measuring = false;
        if (typical - _target > tolerance && _lastSkip is { } last && now - last < SoonAgain)
            _target = _target + Raise < MostDelay ? _target + Raise : MostDelay;
        var change = typical - _target;
        if (change <= tolerance) return new Step(CheckWait, TimeSpan.Zero);
        _lastSkip = now;
        _expected = _target;
        _measuring = true;
        return new Step(change + Settle, change);
    }

    private Step Blind(TimeSpan now)
    {
        _samples.Clear();
        _blindSince ??= now;
        if (_blindSkipped || _lastSkip != null || now - _blindSince < BlindAfter) return new Step(Settle, TimeSpan.Zero);
        _blindSkipped = true;
        return new Step(CheckWait, BlindSkip);
    }
}

sealed partial class WiimController
{
    private CancellationTokenSource? _delayStop;

    private bool HasStreamDelay(string ip) => !IsOtherDevice(ip);

    private void StartKeepingDelay(string ip, PcAudioServer server)
    {
        StopKeepingDelay();
        if (!HasStreamDelay(ip)) return;
        _delayStop = new CancellationTokenSource();
        _ = Task.Run(() => KeepDelayAsync(ip, server, new StreamDelayKeeper(), _delayStop.Token));
    }

    private void StopKeepingDelay()
    {
        _delayStop?.Cancel();
        _delayStop = null;
    }

    private async Task KeepDelayAsync(string ip, PcAudioServer server, StreamDelayKeeper keeper, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        object? listener = null;
        try
        {
            while (!token.IsCancellationRequested)
            {
                TimeSpan? delay = null;
                if (server.LatestListener is { } heard)
                {
                    if (!ReferenceEquals(heard.Listener, listener))
                    {
                        listener = heard.Listener;
                        keeper.Restart();
                    }
                    delay = await StreamDelayAsync(ip, server, listener).ConfigureAwait(false);
                }
                var step = keeper.Next(delay, clock.Elapsed);
                if (token.IsCancellationRequested) return;
                if (step.Skip > TimeSpan.Zero) server.Skip(step.Skip);
                await Task.Delay(step.Wait, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { ErrorLog.Unexpected("PC sound", ex); }
    }

    private async Task<TimeSpan?> StreamDelayAsync(string ip, PcAudioServer server, object listener)
    {
        if (server.LatestListener is not { } before) return null;
        string? status = await SendToDeviceAsync(ip, "getPlayerStatus").ConfigureAwait(false);
        if (server.LatestListener is not { } after || !ReferenceEquals(before.Listener, listener) || !ReferenceEquals(after.Listener, listener)) return null;
        if (JsonField(status, "status") != "play" || !int.TryParse(JsonField(status, "mode"), out int mode) || !IsNetworkMode(mode) ||
            !int.TryParse(JsonField(status, "curpos"), out int position) || position <= 0) return null;
        return (before.Fed + after.Fed) / 2 - TimeSpan.FromMilliseconds(position);
    }
}
