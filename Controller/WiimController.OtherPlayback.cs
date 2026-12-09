using System.Collections.Concurrent;

namespace WiimControl;

sealed partial class WiimController
{
    private const string ComputerStreamTitle = "This computer";
    private const int OtherQueueMisses = 30;
    private const int RestartTrackSeconds = 3;
    private static readonly TimeSpan OtherQueuePoll = TimeSpan.FromSeconds(2);

    private sealed class OtherQueue
    {
        public required List<QueueTrack> Tracks { get; init; }
        public bool Radio { get; init; }
        public int Index { get; set; }
        public string NextUrl { get; set; } = string.Empty;
        public bool Stopped { get; set; }
        public CancellationTokenSource Stop { get; } = new();
    }

    private readonly ConcurrentDictionary<string, OtherQueue> _otherQueues = new();

    internal static bool OtherDeviceCanPlay(QueueTrack track) =>
        track.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || track.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    private async Task<bool> PlayOnOtherAsync(string ip, IReadOnlyList<QueueTrack> tracks, int start, bool radio)
    {
        var playable = tracks.ToList();
        if (playable.Count == 0 || !playable.All(OtherDeviceCanPlay)) return false;
        EndOtherQueue(ip);
        var queue = new OtherQueue { Tracks = playable, Radio = radio, Index = Math.Clamp(start, 0, playable.Count - 1) };
        if (!await OtherPlayIndexAsync(ip, queue, queue.Index).ConfigureAwait(false)) return false;
        _otherQueues[ip] = queue;
        _ = WatchOtherQueueAsync(ip, queue);
        if (ip == _deviceIp) OnWiimRequestSucceeded();
        return true;
    }

    private void EndOtherQueue(string ip)
    {
        if (_otherQueues.TryRemove(ip, out var old)) old.Stop.Cancel();
    }

    private async Task<bool> OtherPlayIndexAsync(string ip, OtherQueue queue, int index)
    {
        var track = queue.Tracks[index];
        string metadata = Didl.TrackMetadata(track, index + 1, queue.Radio);
        if (await OtherTransportAsync(ip, "SetAVTransportURI", ("CurrentURI", track.Url), ("CurrentURIMetaData", metadata)).ConfigureAwait(false) == null) return false;
        if (await OtherTransportAsync(ip, "Play", ("Speed", "1")).ConfigureAwait(false) == null) return false;
        queue.Index = index;
        queue.NextUrl = string.Empty;
        queue.Stopped = false;
        await OtherSetNextAsync(ip, queue).ConfigureAwait(false);
        return true;
    }

    private async Task OtherSetNextAsync(string ip, OtherQueue queue)
    {
        int next = queue.Index + 1;
        if (queue.Radio || next >= queue.Tracks.Count) return;
        var track = queue.Tracks[next];
        if (await OtherTransportAsync(ip, "SetNextAVTransportURI", ("NextURI", track.Url),
                ("NextURIMetaData", Didl.TrackMetadata(track, next + 1, false))).ConfigureAwait(false) != null)
            queue.NextUrl = track.Url;
    }

    private static bool SameTrackUrl(string a, string b) =>
        a.Length > 0 && b.Length > 0 && Uri.UnescapeDataString(a).Equals(Uri.UnescapeDataString(b), StringComparison.OrdinalIgnoreCase);

    private async Task WatchOtherQueueAsync(string ip, OtherQueue queue)
    {
        bool wasPlaying = false;
        int misses = 0;
        while (!queue.Stop.IsCancellationRequested)
        {
            try { await Task.Delay(OtherQueuePoll, queue.Stop.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            var info = await OtherTransportAsync(ip, "GetTransportInfo").ConfigureAwait(false);
            if (info == null)
            {
                if (++misses > OtherQueueMisses) break;
                continue;
            }
            misses = 0;
            string state = Child(info, "CurrentTransportState");
            string uri = Child(await OtherTransportAsync(ip, "GetPositionInfo").ConfigureAwait(false), "TrackURI");
            if (queue.NextUrl.Length > 0 && SameTrackUrl(uri, queue.NextUrl))
            {
                queue.Index++;
                queue.NextUrl = string.Empty;
                await OtherSetNextAsync(ip, queue).ConfigureAwait(false);
                wasPlaying = true;
                continue;
            }
            if (uri.Length > 0 && !SameTrackUrl(uri, queue.Tracks[queue.Index].Url)) break;
            if (state is "PLAYING" or "TRANSITIONING")
            {
                wasPlaying = true;
                continue;
            }
            if (state != "STOPPED" || !wasPlaying) continue;
            wasPlaying = false;
            if (queue.Stopped || queue.Radio || queue.Index + 1 >= queue.Tracks.Count) break;
            if (!await OtherPlayIndexAsync(ip, queue, queue.Index + 1).ConfigureAwait(false)) break;
        }
        if (_otherQueues.TryGetValue(ip, out var current) && ReferenceEquals(current, queue)) _otherQueues.TryRemove(ip, out _);
    }

    private async Task<bool?> OtherQueueStepAsync(string ip, string action)
    {
        if (!_otherQueues.TryGetValue(ip, out var queue) || queue.Radio) return null;
        if (action == "next")
            return queue.Index + 1 < queue.Tracks.Count && await OtherPlayIndexAsync(ip, queue, queue.Index + 1).ConfigureAwait(false);
        var position = await OtherTransportAsync(ip, "GetPositionInfo").ConfigureAwait(false);
        bool restart = Didl.ParseDuration(Child(position, "RelTime")).TotalSeconds > RestartTrackSeconds || queue.Index == 0;
        return await OtherPlayIndexAsync(ip, queue, restart ? queue.Index : queue.Index - 1).ConfigureAwait(false);
    }

    private void NoteOtherStopped(string ip)
    {
        if (_otherQueues.TryGetValue(ip, out var queue)) queue.Stopped = true;
    }

    private QueueTrack? OtherQueueTrack(string ip, string uri) =>
        _otherQueues.TryGetValue(ip, out var queue) && (uri.Length == 0 || SameTrackUrl(uri, queue.Tracks[queue.Index].Url))
            ? queue.Tracks[queue.Index]
            : null;

    private Task<bool> PlayComputerStreamOnOtherAsync(string ip, string url)
    {
        EndOtherQueue(ip);
        var track = new QueueTrack(url, ComputerStreamTitle, string.Empty, string.Empty, string.Empty, TimeSpan.Zero,
            $"http-get:*:audio/wav:*");
        return PlayOnOtherAsync(ip, [track], 0, radio: true);
    }
}
