using Avalonia.Threading;

namespace WiimControl;

internal static class LocalOrder
{
    internal static int Next(int index, int count, int repeat, bool byUser)
    {
        if (index < 0 || count == 0) return -1;
        if (repeat == 1 && !byUser) return index;
        return index + 1 < count ? index + 1 : repeat == 2 ? 0 : -1;
    }
}

sealed partial class WiimController
{
    private static readonly TimeSpan ShareReadAhead = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan WebReadAhead = TimeSpan.FromSeconds(20);
    private DispatcherTimer? _localEndWatch;
    private (QueueTrack Track, Task<byte[]?> Bytes)? _localAhead;
    private (QueueTrack Track, LocalNextTrack Next)? _localPrepared;
    private LocalNextTrack? _localWithdrawn;
    private QueueTrack? _localPreparing;

    private QueueTrack? LocalNextTrackInLine =>
        !LocalPlayerActive || _localStation != null ? null
        : LocalOrder.Next(_localIndex, _localQueue.Count, _localRepeat, byUser: false) is var next and >= 0 ? _localQueue[next] : null;

    private Task<byte[]?> ShareBytesAsync(QueueTrack track)
    {
        if (_localAhead is { } ahead && ReferenceEquals(ahead.Track, track) && !ahead.Bytes.IsFaulted) return ahead.Bytes;
        var bytes = ReadShareTrackAsync(track.Url);
        _localAhead = (track, bytes);
        return bytes;
    }

    private void WatchLocalEnd()
    {
        _localEndWatch ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => PrepareLocalNext());
        _localEndWatch.Start();
    }

    private void ForgetLocalNext()
    {
        _localEndWatch?.Stop();
        _localAhead = null;
        _localPrepared = null;
        _localWithdrawn = null;
        _localPreparing = null;
    }

    private void CheckLocalNext()
    {
        if (LocalPlayerActive && _localStation == null) WatchLocalEnd();
        if (_localPrepared is not { } prepared || ReferenceEquals(prepared.Track, LocalNextTrackInLine)) return;
        _localPrepared = null;
        _localWithdrawn = prepared.Next;
        _localPlayer?.SetNext(null);
    }

    private void PrepareLocalNext()
    {
        if (!LocalPlayerActive || _localStation != null)
        {
            _localEndWatch?.Stop();
            return;
        }
        if (LocalNextTrackInLine is not { } track || _localPrepared != null || ReferenceEquals(_localPreparing, track)) return;
        double length = _localPlayer?.Duration.TotalSeconds ?? 0;
        if (length <= 0) return;
        double left = length - LocalPositionMs / 1000.0;
        if (left <= (IsShareUrl(track.Url) ? ShareReadAhead : WebReadAhead).TotalSeconds) _ = PrepareLocalNextAsync(track);
    }

    private async Task PrepareLocalNextAsync(QueueTrack track)
    {
        int load = _localLoad;
        _localPreparing = track;
        try
        {
            LocalNextTrack next;
            if (IsShareUrl(track.Url))
            {
                if (await ShareBytesAsync(track) is not { } bytes)
                {
                    _localAhead = null;
                    return;
                }
                if (InfoOf(track) == null) RememberLocalInfo(track, await Task.Run(() => TrackTags.Read(bytes)), tagsWin: true);
                next = new LocalNextTrack(null, bytes, LocalContentType(track));
            }
            else
            {
                if (track.ArtUrl.Length == 0 || track.Artist.Length == 0)
                {
                    if (track.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) _ = ReadWebTagsAsync(track);
                    else RememberLocalInfo(track, TrackTagInfo.Empty, tagsWin: false);
                }
                next = new LocalNextTrack(new Uri(track.Url), null, string.Empty);
            }
            if (load != _localLoad || !ReferenceEquals(track, LocalNextTrackInLine)) return;
            _localPrepared = (track, next);
            _localPlayer?.SetNext(next);
        }
        catch (Exception ex)
        {
            ErrorLog.Unexpected("Next song", ex);
        }
        finally
        {
            if (load == _localLoad && _localPrepared == null && ReferenceEquals(track, LocalNextTrackInLine)) _localEndWatch?.Stop();
            if (ReferenceEquals(_localPreparing, track)) _localPreparing = null;
        }
    }

    private void LocalTrackAdvanced(LocalNextTrack arrived)
    {
        if (!LocalPlayerActive) return;
        if (_localPrepared is not { } prepared || !ReferenceEquals(prepared.Next, arrived))
        {
            if (ReferenceEquals(_localWithdrawn, arrived)) LocalTrackEnded();
            return;
        }
        _localPrepared = null;
        int next = LocalOrder.Next(_localIndex, _localQueue.Count, _localRepeat, byUser: false);
        if (next < 0 || !ReferenceEquals(_localQueue[next], prepared.Track))
        {
            LocalTrackEnded();
            return;
        }
        _localIndex = next;
        _localLoad++;
        _localFailures = 0;
        NotifyLocalPlayer();
    }
}
