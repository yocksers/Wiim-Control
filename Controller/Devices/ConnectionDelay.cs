using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;

namespace WiimControl;

enum LinkVerdict { Excellent, Good, Weak, Unreachable }

sealed record LinkResult(string Name, string Ip, LinkVerdict Verdict, bool? Wired, int? Rssi, double? DelayMs, double? VariationMs, double LostPercent);

enum ConnectedKind { Linked, Group, Theater, BarTheater }

sealed record ConnectedSet(ConnectedKind Kind, string HostIp, string? GroupName, List<(string Ip, string Name)> Devices);

sealed record ConnectionPlan(List<ConnectedSet> Sets, List<string> SwitchedOff);

sealed record TheaterLink(string FrontIp, bool Bar, List<(string Ip, string Name)> Speakers);

sealed partial class WiimController
{
    private const int LinkSamples = 30;
    private const int LinkRequestSamples = 10;
    private const int WeakSignalRssi = -75;
    private static readonly TimeSpan LinkSampleGap = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan LinkAnswerLimit = TimeSpan.FromSeconds(1);

    internal async Task<List<LinkResult>> TestConnectionsAsync() =>
        [.. await Task.WhenAll(_knownDevices.ToList().Select(d => TestConnectionAsync(d.Name, d.Ip))).ConfigureAwait(false)];

    private async Task<LinkResult> TestConnectionAsync(string name, string ip)
    {
        var statusTask = SendToDeviceAsync(ip, "getStatusEx");
        await PingOnceAsync(ip).ConfigureAwait(false);
        var pings = new List<Task<double?>>();
        for (int i = 0; i < LinkSamples; i++)
        {
            pings.Add(PingOnceAsync(ip));
            await Task.Delay(LinkSampleGap).ConfigureAwait(false);
        }
        IReadOnlyList<double?> times = await Task.WhenAll(pings).ConfigureAwait(false);
        string? status = await statusTask.ConfigureAwait(false);
        if (status != null && times.All(t => t == null)) times = await TimeRequestsAsync(ip).ConfigureAwait(false);
        return SummarizeLink(name, ip, status, times);
    }

    private static async Task<double?> PingOnceAsync(string ip)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(ip, (int)LinkAnswerLimit.TotalMilliseconds).ConfigureAwait(false);
            return reply.Status == IPStatus.Success ? reply.RoundtripTime : null;
        }
        catch (Exception ex) when (ex is PingException or InvalidOperationException or PlatformNotSupportedException or System.Net.Sockets.SocketException) { return null; }
    }

    private async Task<List<double?>> TimeRequestsAsync(string ip)
    {
        var times = new List<double?>();
        for (int i = 0; i <= LinkRequestSamples; i++)
        {
            var clock = Stopwatch.StartNew();
            double? time = null;
            try
            {
                using var limit = new CancellationTokenSource(LinkAnswerLimit);
                await _http.GetByteArrayAsync($"https://{ip}/httpapi.asp?command=getPlayerStatus", limit.Token).ConfigureAwait(false);
                time = clock.Elapsed.TotalMilliseconds;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException) { }
            if (i > 0) times.Add(time);
            await Task.Delay(LinkSampleGap).ConfigureAwait(false);
        }
        return times;
    }

    internal static LinkResult SummarizeLink(string name, string ip, string? statusEx, IReadOnlyList<double?> times)
    {
        var answered = times.OfType<double>().ToList();
        double lost = times.Count == 0 ? 100 : 100.0 * (times.Count - answered.Count) / times.Count;
        bool? wired = statusEx == null ? null : IsEthernetConnection(statusEx);
        int? rssi = wired == false && int.TryParse(JsonField(statusEx, "RSSI"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int signal) && signal < 0 ? signal : null;
        if (answered.Count == 0) return new LinkResult(name, ip, LinkVerdict.Unreachable, wired, rssi, null, null, 100);
        var sorted = answered.Order().ToList();
        int middle = sorted.Count / 2;
        double delay = sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
        double variation = answered.Count < 2 ? 0 : answered.Zip(answered.Skip(1), (a, b) => Math.Abs(a - b)).Average();
        bool severalLost = times.Count - answered.Count >= 2;
        var verdict = statusEx == null || severalLost || delay > 60 || variation > 30 || rssi < WeakSignalRssi ? LinkVerdict.Weak
            : lost == 0 && delay <= 10 && variation <= 5 ? LinkVerdict.Excellent
            : LinkVerdict.Good;
        return new LinkResult(name, ip, verdict, wired, rssi, delay, variation, lost);
    }

    internal async Task<ConnectionPlan> FindConnectedSetsAsync()
    {
        var groups = GetSavedGroupsAsync();
        var theaters = GetTheaterLinksAsync();
        var snapshot = await GetMultiroomSnapshotAsync().ConfigureAwait(false);
        return PlanConnectionTest(snapshot, await groups.ConfigureAwait(false), await theaters.ConfigureAwait(false), DeviceNameOf);
    }

    internal static ConnectionPlan PlanConnectionTest(MultiroomSnapshot snapshot, List<SavedGroup> groups, List<TheaterLink> theaters, Func<string, string> nameOf)
    {
        var sets = theaters.Select(t => new ConnectedSet(t.Bar ? ConnectedKind.BarTheater : ConnectedKind.Theater, t.FrontIp, null, t.Speakers)).ToList();
        var inTheater = theaters.SelectMany(t => t.Speakers).Select(s => s.Ip).ToHashSet();
        var active = new List<SavedGroup>();
        foreach (string leader in snapshot.LeaderOf.Values.Concat(snapshot.OtherFollowers?.Where(o => o.Value.Count > 0).Select(o => o.Key) ?? []).Distinct())
        {
            if (inTheater.Contains(leader)) continue;
            var group = groups.FirstOrDefault(g => g.LeaderIp == leader && g.Current);
            if (group != null) active.Add(group);
            sets.Add(new ConnectedSet(group != null ? ConnectedKind.Group : ConnectedKind.Linked, leader, group?.Name,
                [(leader, nameOf(leader)), .. snapshot.LeaderOf.Where(l => l.Value == leader).Select(l => (l.Key, nameOf(l.Key))),
                    .. snapshot.OthersOf(leader).Select(o => (o.Address, o.Name))]));
        }
        return new ConnectionPlan(sets, groups.Except(active).Select(g => g.Name).Distinct().ToList());
    }

    internal async Task<List<TheaterLink>> GetTheaterLinksAsync()
    {
        var devices = await GetHomeTheaterDevicesAsync().ConfigureAwait(false);
        var links = await Task.WhenAll(devices.Where(d => d.CanBeFront || IsWiimBar(d.Project)).Select(async front =>
        {
            var state = await GetHomeTheaterAsync(front.Ip, devices).ConfigureAwait(false);
            if (!state.Active || state.Members.Count == 0) return null;
            List<(string Ip, string Name)> speakers = [(front.Ip, front.Name), .. state.Members
                .Select(m => devices.FirstOrDefault(d => SameDeviceId(d.Uuid, m.Uuid))).OfType<HomeTheaterDevice>().DistinctBy(d => d.Ip).Select(d => (d.Ip, d.Name))];
            return new TheaterLink(front.Ip, IsWiimBar(front.Project), speakers);
        })).ConfigureAwait(false);
        return links.OfType<TheaterLink>().ToList();
    }
}
