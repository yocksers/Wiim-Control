using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Threading;

namespace WiimControl;

sealed record DeviceRoute(string Host, IReadOnlyDictionary<int, int> Ports);

static class DeviceRoutes
{
    private static readonly ConcurrentDictionary<string, DeviceRoute> Routes = new(StringComparer.OrdinalIgnoreCase);

    public static bool IsRouted(string ip) => Routes.ContainsKey(ip);

    public static void Replace(IReadOnlyDictionary<string, DeviceRoute> routes)
    {
        foreach (var key in Routes.Keys.Where(k => !routes.ContainsKey(k)).ToList()) Routes.TryRemove(key, out _);
        foreach (var (ip, route) in routes) Routes[ip] = route;
    }

    public static Uri Rewrite(Uri uri)
    {
        if (!uri.IsAbsoluteUri || !Routes.TryGetValue(uri.Host, out var route) || !route.Ports.TryGetValue(uri.Port, out int external)) return uri;
        return new UriBuilder(uri) { Host = route.Host, Port = external }.Uri;
    }

    public sealed class Handler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri is { } uri) request.RequestUri = Rewrite(uri);
            return base.SendAsync(request, cancellationToken);
        }
    }
}

sealed partial class WiimController
{
    private const int DirectSurround = 1;
    private const int HttpsPort = 443;
    private static readonly TimeSpan SurroundRouteRefresh = TimeSpan.FromMinutes(1);
    private readonly DispatcherTimer _surroundRouteTimer = new() { Interval = SurroundRouteRefresh };
    private bool _surroundRoutesRunning;

    private void StartSurroundRoutes()
    {
        _surroundRouteTimer.Tick += async (_, _) => await RefreshSurroundRoutesAsync();
        _surroundRouteTimer.Start();
        _ = RefreshSurroundRoutesAsync();
    }

    private const int DirectSurroundCapabilityBit = 8;

    private static bool HasDirectSurroundCapability(int? capability) =>
        capability is { } bits && (bits & (1 << DirectSurroundCapabilityBit)) != 0;

    private static bool SupportsDirectSurround(string frontIp, List<HomeTheaterMember> members, List<HomeTheaterDevice> devices)
    {
        var front = devices.FirstOrDefault(d => d.Ip == frontIp);
        if (front == null || !IsSoundbar(front.Project) || !HasDirectSurroundCapability(front.GroupCapability)) return false;
        return members.All(m => devices.FirstOrDefault(d => SameDeviceId(d.Uuid, m.Uuid)) is not { GroupCapability: { } } device ||
                                HasDirectSurroundCapability(device.GroupCapability));
    }

    internal static int? SurroundNetworkType(JsonObject? group) =>
        group?["network_type"] is JsonNode value && int.TryParse(value.ToString(), out int type) ? type : null;

    internal async Task<bool> SetSurroundConnectionAsync(string frontIp, int networkType)
    {
        var groups = await GetNameGroupsAsync(frontIp).ConfigureAwait(false);
        if (groups?["grouplist"] is not JsonArray || HomeTheaterGroup(groups) is not { } group) return false;
        group["network_type"] = networkType;
        groups["updater"] = "WiimControl";
        if (!CommandSucceeded(await PostCommandAsync(frontIp, "multiroom:savenamegrouplist:" + groups.ToJsonString()).ConfigureAwait(false))) return false;
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(20)).ConfigureAwait(false);
            await Dispatcher.UIThread.InvokeAsync(RefreshSurroundRoutesAsync);
        });
        return true;
    }

    private async Task RefreshSurroundRoutesAsync()
    {
        if (_surroundRoutesRunning) return;
        _surroundRoutesRunning = true;
        try
        {
            var routes = new Dictionary<string, DeviceRoute>(StringComparer.OrdinalIgnoreCase);
            var added = new List<KnownDevice>();
            foreach (var bar in _knownDevices.Where(d => IsSoundbar(_deviceProjects.GetValueOrDefault(d.Ip)) && !DeviceRoutes.IsRouted(d.Ip)).ToList())
            {
                var groups = await GetNameGroupsAsync(bar.Ip).ConfigureAwait(false);
                if (groups == null || HomeTheaterGroup(groups) is not { } group || SurroundNetworkType(group) != DirectSurround) continue;
                var slaves = (group["slavelist"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
                foreach (var (route, uuid, name) in await SurroundRoutesFromBarAsync(bar.Ip).ConfigureAwait(false))
                {
                    var slave = slaves.FirstOrDefault(s => SameDeviceId(s["uuid"]?.ToString() ?? string.Empty, uuid));
                    string slaveIp = slave?["ipv4"]?.ToString() ?? string.Empty;
                    var known = _knownDevices.FirstOrDefault(k => SameDeviceId(k.Uuid, uuid));
                    if (known.Ip != null) routes[known.Ip] = route;
                    if (slaveIp.Length > 0) routes[slaveIp] = route;
                    if (known.Ip == null && slaveIp.Length > 0 && !_knownDevices.Any(k => k.Ip == slaveIp) && !added.Any(a => a.Ip == slaveIp))
                        added.Add(new KnownDevice(name.Length > 0 ? name : slave?["name"]?.ToString() ?? "WiiM surround", slaveIp, uuid));
                }
            }
            DeviceRoutes.Replace(routes);
            if (added.Count > 0)
            {
                _knownDevices.AddRange(added);
                SaveConfig();
                RefreshDeviceStatusUi();
                _settingsWindow?.OnDevicesAdded();
            }
        }
        catch (Exception ex) { ErrorLog.Unexpected("Surround connection", ex); }
        finally { _surroundRoutesRunning = false; }
    }

    private async Task<List<(DeviceRoute Route, string Uuid, string Name)>> SurroundRoutesFromBarAsync(string barIp)
    {
        var found = new List<(DeviceRoute, string, string)>();
        string? reply = await SendToDeviceAsync(barIp, "getSurroundNatInfo").ConfigureAwait(false);
        JsonNode? root;
        try { root = JsonNode.Parse(reply ?? string.Empty); }
        catch (JsonException) { return found; }
        if (root?["result"]?.ToString() != "ok" || root["upstream_ip"]?.ToString() is not { Length: > 0 } upstream || root["devices"] is not JsonArray devices)
            return found;
        foreach (var device in devices.OfType<JsonObject>())
        {
            var ports = new Dictionary<int, int>();
            foreach (var port in (device["ports"] as JsonArray)?.OfType<JsonObject>() ?? [])
            {
                if (!string.Equals(port["protocol"]?.ToString(), "tcp", StringComparison.OrdinalIgnoreCase)) continue;
                if (int.TryParse(port["local"]?.ToString(), out int local) && int.TryParse(port["external"]?.ToString(), out int external) && external > 0)
                    ports[local] = external;
            }
            if (!ports.TryGetValue(HttpsPort, out int https)) continue;
            string? status = await SendToDeviceAsync($"{upstream}:{https}", "getStatusEx").ConfigureAwait(false);
            if (JsonField(status, "uuid") is not { Length: > 0 } uuid) continue;
            found.Add((new DeviceRoute(upstream, ports), uuid, JsonField(status, "DeviceName") ?? string.Empty));
        }
        return found;
    }
}
