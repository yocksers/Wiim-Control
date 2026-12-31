using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Xml.Linq;

namespace WiimControl;

static class WiimDiscovery
{
    private static readonly string[] SearchTargets =
        ["ssdp:all", "urn:schemas-upnp-org:device:MediaRenderer:1"];

    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan ApiProbeTimeout = TimeSpan.FromSeconds(3);
    private const int ApiPort = 443;
    private const int ScanParallelism = 48;
    private static readonly TimeSpan ScanMargin = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxScanTime = TimeSpan.FromSeconds(30);

    private static readonly HttpClient ProbeHttp = new(new HttpClientHandler
    {
        ServerCertificateCustomValidationCallback = (_, _, _, _) => true
    })
    { Timeout = ProbeTimeout };

    private static readonly HttpClient ApiProbeHttp = new(new HttpClientHandler
    {
        ServerCertificateCustomValidationCallback = (_, _, _, _) => true
    })
    { Timeout = ApiProbeTimeout };

    private static async Task<bool> AcceptsConnectionAsync(IPAddress ip, CancellationToken token)
    {
        using var client = new TcpClient();
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
        wait.CancelAfter(ProbeTimeout);
        try
        {
            await client.ConnectAsync(ip, ApiPort, wait.Token);
            return true;
        }
        catch (Exception) { return false; }
    }

    public static async Task<List<KnownDevice>> DiscoverAsync(TimeSpan timeout, bool includePairedSubs = false) =>
        (await DiscoverAllAsync(timeout, includePairedSubs)).Wiims;

    public static async Task<DiscoveryResult> DiscoverAllAsync(TimeSpan timeout, bool includePairedSubs = false)
    {
        var hosts = GetSubnetHostAddresses();
        var ssdpTask = DiscoverViaSsdpAsync(timeout);
        var scanTask = ScanSubnetAsync(hosts, ScanBudget(hosts.Count, timeout));
        await Task.WhenAll(ssdpTask, scanTask);

        var merged = new Dictionary<string, KnownDevice>();
        foreach (var d in ssdpTask.Result.Wiims) merged[d.Ip] = d;
        foreach (var d in scanTask.Result)
        {
            if (!merged.TryGetValue(d.Ip, out var existing)) merged[d.Ip] = d;
            else merged[d.Ip] = existing with
            {
                Name = d.Name.Length > 0 && d.Name != UnnamedDevice ? d.Name : existing.Name,
                Uuid = existing.Uuid.Length > 0 ? existing.Uuid : d.Uuid
            };
        }

        var identified = await Task.WhenAll(merged.Values.Select(async d =>
        {
            string? status = await FetchStatusAsync(d.Ip);
            return (Device: d.Uuid.Length > 0 ? d : d with { Uuid = UuidOf(status) ?? string.Empty }, Master: WiimController.SubMasterOf(status));
        }));
        var online = identified.Select(i => i.Device.Uuid).Where(u => u.Length > 0).ToList();
        var withIds = identified
            .Where(i => includePairedSubs || i.Master == null || !online.Any(u => WiimController.SameDeviceId(u, i.Master)))
            .Select(i => i.Device).ToList();
        var own = GetCandidateLocalAddresses().Select(a => a.ToString()).ToHashSet();
        var others = ssdpTask.Result.Others
            .Where(o => !merged.ContainsKey(o.Ip) && !own.Contains(o.Ip))
            .GroupBy(o => o.Ip)
            .Select(g => g.First())
            .OrderBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return new DiscoveryResult(withIds, others);
    }

    public static async Task<string?> FetchUuidAsync(string ip) => UuidOf(await FetchStatusAsync(ip));

    private static async Task<string?> FetchStatusAsync(string ip)
    {
        try { return await ApiProbeHttp.GetStringAsync($"https://{ip}/httpapi.asp?command=getStatusEx"); }
        catch (Exception) { return null; }
    }

    private static string? UuidOf(string? statusEx)
    {
        if (statusEx == null) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(statusEx);
            return doc.RootElement.TryGetProperty("uuid", out var uuid) && uuid.GetString() is { Length: > 0 } value ? value : null;
        }
        catch (Exception) { return null; }
    }

    private static async Task<(List<KnownDevice> Wiims, List<UpnpRenderer> Others)> DiscoverViaSsdpAsync(TimeSpan timeout)
    {
        var confirmed = new ConcurrentDictionary<string, string?>();
        var candidateLocations = new ConcurrentDictionary<string, byte>();
        using var cts = new CancellationTokenSource(timeout);

        var localAddresses = GetCandidateLocalAddresses();
        if (localAddresses.Count == 0) localAddresses.Add(IPAddress.Any);

        var clients = new List<UdpClient>();
        var listenTasks = new List<Task>();
        var mcastEndpoint = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);

        foreach (var addr in localAddresses)
        {
            UdpClient client;
            try { client = new UdpClient(new IPEndPoint(addr, 0)); }
            catch { continue; }

            clients.Add(client);
            listenTasks.Add(ListenAsync(client, confirmed, candidateLocations, cts.Token));

            foreach (var st in SearchTargets)
            {
                var msg = BuildSearchMessage(st);
                try { await client.SendAsync(msg, msg.Length, mcastEndpoint); } catch { }
            }
        }

        if (clients.Count == 0) return ([], []);

        try { await Task.WhenAll(listenTasks); } catch { }
        foreach (var c in clients) c.Dispose();

        var results = new ConcurrentDictionary<string, KnownDevice>();
        await Task.WhenAll(confirmed.Select(async found =>
        {
            var description = await TryGetDescriptionAsync(found.Value);
            if (description != null && IsServerOnly(description))
            {
                if (await IdentifyAsync(found.Key) is { } identified) results[found.Key] = identified;
            }
            else results[found.Key] = new KnownDevice(PlayerNameOf(description) ?? UnnamedDevice, found.Key, string.Empty);
        }));

        var others = new ConcurrentDictionary<string, UpnpRenderer>();
        await ResolveUnconfirmedAsync(candidateLocations.Keys, results, others);
        return (results.Values.ToList(), others.Values.Where(o => !results.ContainsKey(o.Ip)).ToList());
    }

    private static byte[] BuildSearchMessage(string searchTarget) => Encoding.ASCII.GetBytes(
        "M-SEARCH * HTTP/1.1\r\n" +
        "HOST: 239.255.255.250:1900\r\n" +
        "MAN: \"ssdp:discover\"\r\n" +
        "MX: 3\r\n" +
        $"ST: {searchTarget}\r\n\r\n");

    private static async Task ListenAsync(
        UdpClient client, ConcurrentDictionary<string, string?> confirmed,
        ConcurrentDictionary<string, byte> candidateLocations, CancellationToken token)
    {
        try
        {
            while (true)
            {
                var result = await client.ReceiveAsync(token);
                var text = Encoding.ASCII.GetString(result.Buffer);
                var locationLine = text.Split("\r\n")
                    .FirstOrDefault(l => l.StartsWith("location:", StringComparison.OrdinalIgnoreCase));
                var location = locationLine?[(locationLine.IndexOf(':') + 1)..].Trim();

                if (text.Contains("wiim", StringComparison.OrdinalIgnoreCase))
                {
                    bool server = text.Contains(":MediaServer:", StringComparison.OrdinalIgnoreCase);
                    confirmed.AddOrUpdate(result.RemoteEndPoint.Address.ToString(), location, (_, old) => server && old != null ? old : location);
                }
                else if (location != null)
                    candidateLocations.TryAdd(location, 0);
            }
        }
        catch { }
    }

    private static async Task<KnownDevice?> IdentifyAsync(string ip) =>
        IPAddress.TryParse(ip, out var address) ? await ProbeWiimApiAsync(address, CancellationToken.None) : null;

    private static async Task<XDocument?> TryGetDescriptionAsync(string? location)
    {
        if (location is null || !Uri.TryCreate(location, UriKind.Absolute, out var uri)) return null;
        try { return XDocument.Parse(await ProbeHttp.GetStringAsync(uri)); }
        catch { return null; }
    }

    private static XNamespace NamespaceOf(XDocument description) =>
        description.Root?.GetDefaultNamespace() ?? XNamespace.Get("urn:schemas-upnp-org:device-1-0");

    private static XElement? DeviceOfType(XDocument description, string type)
    {
        var ns = NamespaceOf(description);
        return description.Descendants(ns + "device")
            .FirstOrDefault(d => (d.Element(ns + "deviceType")?.Value ?? string.Empty).Contains(type, StringComparison.Ordinal));
    }

    internal static bool IsServerOnly(XDocument description) =>
        DeviceOfType(description, ":MediaRenderer:") == null && DeviceOfType(description, ":MediaServer:") != null;

    private static string? PlayerNameOf(XDocument? description)
    {
        if (description == null) return null;
        var ns = NamespaceOf(description);
        return (DeviceOfType(description, ":MediaRenderer:") ?? description.Descendants(ns + "device").FirstOrDefault())?.Element(ns + "friendlyName")?.Value;
    }

    private static async Task ResolveUnconfirmedAsync(IEnumerable<string> locations, ConcurrentDictionary<string, KnownDevice> results,
        ConcurrentDictionary<string, UpnpRenderer> others)
    {
        var tasks = locations.Select(async location =>
        {
            if (!Uri.TryCreate(location, UriKind.Absolute, out var uri) || results.ContainsKey(uri.Host)) return;
            try
            {
                var xml = await ProbeHttp.GetStringAsync(uri);
                var doc = XDocument.Parse(xml);
                var ns = doc.Root?.GetDefaultNamespace() ?? XNamespace.Get("urn:schemas-upnp-org:device-1-0");
                var device = doc.Descendants(ns + "device").FirstOrDefault();
                var friendlyName = device?.Element(ns + "friendlyName")?.Value ?? uri.Host;
                var manufacturer = device?.Element(ns + "manufacturer")?.Value ?? string.Empty;

                if (manufacturer.Contains("linkplay", StringComparison.OrdinalIgnoreCase)
                    || manufacturer.Contains("audio pro", StringComparison.OrdinalIgnoreCase)
                    || friendlyName.Contains("wiim", StringComparison.OrdinalIgnoreCase))
                {
                    if (!IsServerOnly(doc)) results[uri.Host] = new KnownDevice(friendlyName, uri.Host, string.Empty);
                    else if (await IdentifyAsync(uri.Host) is { } identified) results[uri.Host] = identified;
                }
                else if (RendererFrom(doc, uri) is { } renderer) others.TryAdd(renderer.Udn.Length > 0 ? renderer.Udn : location, renderer);
            }
            catch { }
        });
        await Task.WhenAll(tasks);
    }

    internal static UpnpRenderer? RendererFrom(XDocument doc, Uri location)
    {
        var ns = doc.Root?.GetDefaultNamespace() ?? XNamespace.Get("urn:schemas-upnp-org:device-1-0");
        var devices = doc.Descendants(ns + "device").ToList();
        var renderer = devices.FirstOrDefault(d => (d.Element(ns + "deviceType")?.Value ?? string.Empty).Contains(":MediaRenderer:", StringComparison.Ordinal));
        if (renderer == null) return null;
        var services = renderer.Element(ns + "serviceList")?.Elements(ns + "service")
            .Select(s => s.Element(ns + "serviceType")?.Value ?? string.Empty).ToList() ?? [];
        if (!services.Any(s => s.Contains(":AVTransport:", StringComparison.Ordinal)) ||
            !services.Any(s => s.Contains(":RenderingControl:", StringComparison.Ordinal))) return null;
        var root = devices.FirstOrDefault();
        string Field(string name) =>
            (renderer.Element(ns + name)?.Value is { Length: > 0 } own ? own : root?.Element(ns + name)?.Value ?? string.Empty).Trim();
        string name = Field("friendlyName");
        return new UpnpRenderer(name.Length > 0 ? name : location.Host, location.Host, Field("UDN"), location.ToString(), Field("manufacturer"),
            Field("modelName"));
    }

    private static List<IPAddress> GetCandidateLocalAddresses()
    {
        var result = new List<IPAddress>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                foreach (var addrInfo in nic.GetIPProperties().UnicastAddresses)
                    if (addrInfo.Address.AddressFamily == AddressFamily.InterNetwork)
                        result.Add(addrInfo.Address);
            }
        }
        catch { }
        return result;
    }

    internal static TimeSpan ScanBudget(int hostCount, TimeSpan minimum)
    {
        int rounds = (hostCount + ScanParallelism - 1) / ScanParallelism;
        var budget = ProbeTimeout * 2 * rounds + ApiProbeTimeout + ScanMargin;
        return budget < minimum ? minimum : budget > MaxScanTime ? MaxScanTime : budget;
    }

    private static async Task<List<KnownDevice>> ScanSubnetAsync(List<IPAddress> hosts, TimeSpan timeout)
    {
        var results = new ConcurrentDictionary<string, KnownDevice>();
        if (hosts.Count == 0) return [];

        using var cts = new CancellationTokenSource(timeout);
        var options = new ParallelOptions { MaxDegreeOfParallelism = ScanParallelism, CancellationToken = cts.Token };
        try
        {
            await Parallel.ForEachAsync(hosts, options, async (ip, ct) =>
            {
                var device = await ProbeWiimApiAsync(ip, ct);
                if (device is { } d) results[d.Ip] = d;
            });
        }
        catch (OperationCanceledException) { }
        return results.Values.ToList();
    }

    private const string UnnamedDevice = "WiiM device";

    internal static bool IsWiimFamily(string hardware, string project, string deviceName, string firmware) =>
        hardware.Contains("wiim", StringComparison.OrdinalIgnoreCase)
        || project.Contains("wiim", StringComparison.OrdinalIgnoreCase)
        || deviceName.Contains("wiim", StringComparison.OrdinalIgnoreCase)
        || project.StartsWith("Muzo_", StringComparison.OrdinalIgnoreCase)
        || WiimController.IsKnownProject(project)
        || firmware.StartsWith("Linkplay.", StringComparison.OrdinalIgnoreCase);

    private static async Task<KnownDevice?> ProbeWiimApiAsync(IPAddress ip, CancellationToken token)
    {
        if (!await AcceptsConnectionAsync(ip, token)) return null;
        foreach (var command in new[] { "getStatusEx", "getStatus" })
        {
            try
            {
                string json;
                try { json = await ApiProbeHttp.GetStringAsync($"https://{ip}/httpapi.asp?command={command}", token); }
                catch (HttpRequestException ex) when (ex.StatusCode == null) { return null; }
                catch (TaskCanceledException) { return null; }
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                string hardware = doc.RootElement.TryGetProperty("hardware", out var hw) ? hw.GetString() ?? "" : "";
                string project  = doc.RootElement.TryGetProperty("project", out var pr) ? pr.GetString() ?? "" : "";
                string deviceName = doc.RootElement.TryGetProperty("DeviceName", out var dn) ? dn.GetString() ?? "" : "";
                string uuid = doc.RootElement.TryGetProperty("uuid", out var id) ? id.GetString() ?? "" : "";
                string firmware = doc.RootElement.TryGetProperty("firmware", out var fw) ? fw.GetString() ?? "" : "";

                if (IsWiimFamily(hardware, project, deviceName, firmware))
                {
                    var name = !string.IsNullOrWhiteSpace(deviceName) ? deviceName
                        : !string.IsNullOrWhiteSpace(project) ? WiimController.ModelName(project) : UnnamedDevice;
                    return new KnownDevice(name, ip.ToString(), uuid);
                }
            }
            catch { }
        }
        return null;
    }

    private static List<IPAddress> GetSubnetHostAddresses()
    {
        var result = new List<IPAddress>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                foreach (var addrInfo in nic.GetIPProperties().UnicastAddresses)
                {
                    if (addrInfo.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var mask = addrInfo.IPv4Mask;
                    if (mask is null) continue;

                    uint ip   = BitConverter.ToUInt32([.. addrInfo.Address.GetAddressBytes().Reverse()], 0);
                    uint m    = BitConverter.ToUInt32([.. mask.GetAddressBytes().Reverse()], 0);
                    uint network   = ip & m;
                    uint broadcast = network | ~m;
                    uint hostCount = ~m;
                    if (hostCount == 0 || hostCount > 1024) continue;

                    for (uint h = network + 1; h < broadcast; h++)
                        result.Add(new IPAddress([.. BitConverter.GetBytes(h).Reverse()]));
                }
            }
        }
        catch { }
        return result.Distinct().ToList();
    }
}
