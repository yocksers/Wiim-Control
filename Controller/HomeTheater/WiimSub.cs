using System.Text.Json.Nodes;

namespace WiimControl;

sealed record PairedSub(string Uuid, string Name, bool Wired, bool Online);

sealed record SubCandidate(string Ip, string Uuid, string Name, string PairedTo);

sealed record DeviceIdentity(string Ip, string Uuid, string Name, string Project);

sealed record SubHost(KnownDevice Device, bool Wired);

sealed partial class WiimController
{
    private const string WiredSubType = "local";
    private const string WirelessSubType = "wireless";
    private static readonly TimeSpan SubPairTimeout = TimeSpan.FromSeconds(40);
    private static readonly string[] WirelessSubProjects = ["WiiM_Bar"];
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _wirelessSubOf = new();

    internal static bool PairsWirelessSub(string? project) =>
        project is { Length: > 0 } && WirelessSubProjects.Any(p => project.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    internal static string WirelessSubRequest(string subUuid) => new JsonObject { ["uuid"] = subUuid }.ToJsonString();

    internal static string WirelessSubSetting(string subUuid, string key, double value) =>
        new JsonObject
        {
            ["uuid"] = subUuid,
            ["SubLPF"] = new JsonObject { [key] = key == "sub_delay" ? JsonValue.Create(Math.Round(value, 3)) : JsonValue.Create((int)Math.Round(value)) }
        }.ToJsonString();

    internal static string? WirelessSubSettings(string? json, string subUuid)
    {
        try
        {
            if (JsonNode.Parse(json ?? string.Empty) is not JsonObject root) return null;
            if (root["devList"] is JsonArray list)
            {
                var items = list.OfType<JsonObject>().ToList();
                var match = items.FirstOrDefault(i => i["uuid"]?.ToString().Equals(subUuid, StringComparison.OrdinalIgnoreCase) == true) ?? items.FirstOrDefault();
                return match?["SubLPF"] is JsonObject settings ? settings.ToJsonString() : null;
            }
            if (root["SubLPF"] is JsonObject direct) return direct.ToJsonString();
            return root["cross"] != null ? root.ToJsonString() : null;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException) { return null; }
    }

    private async Task<SubwooferInfo?> GetWirelessSubSettingsAsync(string ip, PairedSub sub)
    {
        string? reply = await SendToDeviceAsync(ip, "getMRMSubLPF:" + WirelessSubRequest(sub.Uuid)).ConfigureAwait(false);
        return ParseSubwoofer(WirelessSubSettings(reply, sub.Uuid), knownModel: true);
    }

    internal static bool IsWiimSub(string? project) =>
        project is { Length: > 0 } && (project.Contains("WiiM_SUB", StringComparison.OrdinalIgnoreCase) ||
                                       project.Contains("WiiM_Sub_Pro", StringComparison.OrdinalIgnoreCase));

    internal static bool IsPairedSubStatus(string? statusEx) =>
        IsWiimSub(ProjectOf(statusEx)) && JsonField(statusEx, "sub_master_uuid")?.Trim().Length > 0;

    private static readonly TimeSpan FollowerSubRecheck = TimeSpan.FromMinutes(10);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (bool Sub, DateTime At)> _followerSubs = new();

    private async Task<bool> IsPairedSubAsync(string ip, IReadOnlyDictionary<string, string?> knownStatuses)
    {
        if (knownStatuses.TryGetValue(ip, out var status) && status != null) return IsPairedSubStatus(status);
        if (_followerSubs.TryGetValue(ip, out var known) && DateTime.UtcNow - known.At < FollowerSubRecheck) return known.Sub;
        bool sub = IsPairedSubStatus(await SendToDeviceAsync(ip, "getStatusEx").ConfigureAwait(false));
        _followerSubs[ip] = (sub, DateTime.UtcNow);
        return sub;
    }

    internal static string? SubMasterOf(string? statusEx) =>
        IsPairedSubStatus(statusEx) ? JsonField(statusEx, "sub_master_uuid")!.Trim() : null;

    private enum SubMasterState { Online, Offline, Unsure }

    private const int SubMasterMissesForOffline = 2;
    private static readonly TimeSpan NetworkSeenLifetime = TimeSpan.FromMinutes(2);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _orphanSubs = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _subMasterMisses = new();
    private readonly SemaphoreSlim _networkSeenGate = new(1, 1);
    private (List<string> Uuids, DateTime At) _networkSeen = ([], DateTime.MinValue);

    internal string? OrphanSubMaster(string ip) => _orphanSubs.TryGetValue(ip, out var master) ? master : null;

    internal string? DeviceNameOfId(string uuid) =>
        _knownDevices.Where(d => SameDeviceId(d.Uuid, uuid)).Select(d => d.Name).FirstOrDefault();

    private async Task<SubMasterState> SubMasterStateAsync(string master, IReadOnlyCollection<string> answering)
    {
        bool online = answering.Any(u => SameDeviceId(u, master));
        if (!online && !_knownDevices.Any(d => SameDeviceId(d.Uuid, master)))
            online = await SeenOnNetworkAsync(master).ConfigureAwait(false);
        string key = NormalizeUuid(master);
        if (online)
        {
            _subMasterMisses.TryRemove(key, out _);
            return SubMasterState.Online;
        }
        return _subMasterMisses.AddOrUpdate(key, 1, (_, misses) => misses + 1) >= SubMasterMissesForOffline
            ? SubMasterState.Offline : SubMasterState.Unsure;
    }

    private async Task<bool> SeenOnNetworkAsync(string uuid)
    {
        await _networkSeenGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (DateTime.UtcNow - _networkSeen.At > NetworkSeenLifetime)
                _networkSeen = ((await TryDiscoverDevicesAsync().ConfigureAwait(false)).Select(d => d.Uuid).ToList(), DateTime.UtcNow);
            return _networkSeen.Uuids.Any(u => SameDeviceId(u, uuid));
        }
        finally { _networkSeenGate.Release(); }
    }

    private async Task SortPairedSubsAsync(IEnumerable<(KnownDevice Device, string? Status)> replies, IReadOnlyCollection<string> answering)
    {
        var hide = new List<KnownDevice>();
        var orphans = new Dictionary<string, string>();
        var settled = new HashSet<string>();
        foreach (var (device, status) in replies)
        {
            if (SubMasterOf(status) is not { } master)
            {
                settled.Add(device.Ip);
                continue;
            }
            switch (await SubMasterStateAsync(master, answering).ConfigureAwait(false))
            {
                case SubMasterState.Online:
                    hide.Add(device);
                    settled.Add(device.Ip);
                    break;
                case SubMasterState.Offline:
                    orphans[device.Ip] = master;
                    settled.Add(device.Ip);
                    break;
            }
        }
        var quiet = hide.Where(s => _orphanSubs.ContainsKey(s.Ip)).Select(s => s.Ip).ToHashSet();
        bool changed = false;
        foreach (var ip in settled)
            if (!orphans.ContainsKey(ip) && _orphanSubs.TryRemove(ip, out _)) changed = true;
        foreach (var (ip, master) in orphans)
            if (!_orphanSubs.TryGetValue(ip, out var old) || old != master)
            {
                _orphanSubs[ip] = master;
                changed = true;
            }
        if (hide.Count > 0) HidePairedSubs(hide, quiet);
        else if (changed) _settingsWindow?.OnPairedSubsChanged();
    }

    private void HidePairedSubs(IReadOnlyList<KnownDevice> subs, IReadOnlySet<string> quiet) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        var removed = subs.Where(s => _knownDevices.Any(k => k.Ip == s.Ip)).ToList();
        if (removed.Count == 0) return;
        foreach (var subDevice in removed) RemoveDevice(subDevice);
        SaveConfig();
        _settingsWindow?.OnDevicesAdded();
        var told = removed.Where(s => !quiet.Contains(s.Ip)).ToList();
        if (told.Count == 0) return;
        Notify(told.Count == 1
            ? $"{told[0].Name} is a WiiM Sub paired with another device, so it's now shown as part of that device"
            : $"{told.Count} WiiM Subs are paired with other devices, so they're now shown as part of those devices");
    });

    internal async Task<List<SubHost>> FindSubHostsAsync(string subIp)
    {
        var hosts = await Task.WhenAll(_knownDevices.Where(d => d.Ip != subIp).ToList().Select(async d =>
        {
            string? status = await SendToDeviceAsync(d.Ip, "getStatusEx").ConfigureAwait(false);
            if (status == null || IsWiimSub(ProjectOf(status))) return null;
            return await CheckSubwooferSupportAsync(d.Ip).ConfigureAwait(false) == true ? new SubHost(d, HasSubwooferOutput(ProjectOf(status))) : null;
        })).ConfigureAwait(false);
        return hosts.Where(h => h != null).Select(h => h!).ToList();
    }

    internal async Task<bool> PairOrphanSubAsync(KnownDevice sub, string hostIp, bool wired)
    {
        string? status = await SendToDeviceAsync(sub.Ip, "getStatusEx").ConfigureAwait(false);
        if (JsonField(status, "uuid") is not { Length: > 0 } uuid) return false;
        var candidate = new SubCandidate(sub.Ip, uuid, JsonField(status, "DeviceName") ?? sub.Name, JsonField(status, "sub_master_uuid") ?? string.Empty);
        if (!await PairSubAsync(hostIp, candidate, wired).ConfigureAwait(false)) return false;
        _subMasterMisses.Clear();
        await GetMultiroomSnapshotAsync().ConfigureAwait(false);
        return true;
    }

    internal static List<PairedSub>? ParsePairedSubs(string? json)
    {
        try
        {
            if (JsonNode.Parse(json ?? string.Empty) is not JsonObject root || root["subwoofer"] is not JsonArray list) return null;
            return list.OfType<JsonObject>()
                .Select(s => new PairedSub(Text(s["uuid"]), Text(s["name"]), Text(s["type"]) == WiredSubType, Text(s["online"]) == "1"))
                .Where(s => s.Uuid.Length > 0)
                .ToList();
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException) { return null; }

        static string Text(JsonNode? node) => node?.ToString() ?? string.Empty;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _subwooferSupport = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _highPassSupport = new();

    internal bool? SubwooferSupport(string ip) => _subwooferSupport.TryGetValue(ip, out bool supported) ? supported : null;

    internal bool? HighPassSupport(string ip) => _highPassSupport.TryGetValue(ip, out bool supported) ? supported : null;

    internal static bool HasHighPass(string? acousticCapability, string? mainProtect)
    {
        try
        {
            if (JsonNode.Parse(acousticCapability ?? string.Empty) is JsonObject root) return root["MainProtect"] is JsonObject;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException) { }
        return ParseHighPassFilter(mainProtect) != null;
    }

    internal static bool HasSubwooferCapability(string? acousticCapability)
    {
        try { return JsonNode.Parse(acousticCapability ?? string.Empty) is JsonObject root && root["SubLPF"] is JsonObject; }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException) { return false; }
    }

    internal async Task<bool?> CheckSubwooferSupportAsync(string ip)
    {
        if (_subwooferSupport.TryGetValue(ip, out bool known)) return known;
        var status = SendToDeviceAsync(ip, "getStatusEx");
        var capability = SendToDeviceAsync(ip, "GetAcousticCapability");
        var pairing = SendToDeviceAsync(ip, "multiroom:subwooferGetPairInfo");
        var highPass = SendToDeviceAsync(ip, "getMainProtect");
        await Task.WhenAll(status, capability, pairing, highPass).ConfigureAwait(false);
        if (status.Result == null) return null;
        string? project = ProjectOf(status.Result);
        _highPassSupport[ip] = !IsWiimSub(project) && HasHighPass(capability.Result, highPass.Result);
        if (IsWiimSub(project)) return _subwooferSupport[ip] = false;
        bool supported = HasSubwooferOutput(project) || PairsWirelessSub(project) || HasSubwooferCapability(capability.Result) ||
                         ParsePairedSubs(pairing.Result) != null;
        return _subwooferSupport[ip] = supported;
    }

    internal async Task<List<PairedSub>?> GetPairedSubsAsync(string ip) =>
        ParsePairedSubs(await SendToDeviceAsync(ip, "multiroom:subwooferGetPairInfo").ConfigureAwait(false));

    internal async Task<(List<SubCandidate> Subs, List<DeviceIdentity> Devices)> FindWiimSubsAsync()
    {
        var found = await TryDiscoverDevicesAsync(includePairedSubs: true).ConfigureAwait(false);
        var ips = found.Select(d => d.Ip).Concat(_knownDevices.Select(d => d.Ip)).Distinct().ToList();
        var identities = await Task.WhenAll(ips.Select(async ip =>
        {
            string? status = await SendToDeviceAsync(ip, "getStatusEx").ConfigureAwait(false);
            if (status == null) return null;
            return new
            {
                Device = new DeviceIdentity(ip, JsonField(status, "uuid") ?? string.Empty, JsonField(status, "DeviceName") ?? ip,
                    ProjectOf(status) ?? string.Empty),
                PairedTo = JsonField(status, "sub_master_uuid") ?? string.Empty
            };
        })).ConfigureAwait(false);
        var all = identities.Where(i => i != null).Select(i => i!).ToList();
        var subs = all.Where(i => IsWiimSub(i.Device.Project) && i.Device.Uuid.Length > 0)
            .Select(i => new SubCandidate(i.Device.Ip, i.Device.Uuid, i.Device.Name, i.PairedTo))
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return (subs, all.Select(i => i.Device).ToList());
    }

    internal static string PairUuid(string uuid)
    {
        if (uuid.Length <= 24) return uuid;
        if (!uuid.StartsWith("uuid:", StringComparison.OrdinalIgnoreCase)) return uuid[..24];
        string plain = uuid[5..].Replace("-", string.Empty).ToUpperInvariant();
        return plain.Length > 24 ? plain[..24] : plain;
    }

    internal static string SubPairRequest(string mainIp, string mainName, string mainUuid, bool wired) =>
        new JsonObject
        {
            ["ip"] = mainIp, ["name"] = mainName, ["type"] = wired ? WiredSubType : WirelessSubType, ["uuid"] = PairUuid(mainUuid)
        }.ToJsonString();

    internal async Task<bool> PairSubAsync(string ip, SubCandidate sub, bool wired)
    {
        string? status = await SendToDeviceAsync(ip, "getStatusEx").ConfigureAwait(false);
        if (JsonField(status, "uuid") is not { Length: > 0 } mainUuid) return false;
        string mainName = JsonField(status, "DeviceName") is { Length: > 0 } name ? name : _knownDevices.FirstOrDefault(d => d.Ip == ip).Name ?? ip;
        await SendToDeviceAsync(ip, "multiroom:subwooferForget:" + WirelessSubRequest(PairUuid(sub.Uuid))).ConfigureAwait(false);
        if (!CommandSucceeded(await SendToDeviceAsync(sub.Ip, "multiroom:subwooferPair:" + SubPairRequest(ip, mainName, mainUuid, wired)).ConfigureAwait(false)))
            return false;
        var deadline = DateTime.UtcNow + SubPairTimeout;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(2000).ConfigureAwait(false);
            var paired = await GetPairedSubsAsync(ip).ConfigureAwait(false);
            if (paired?.Any(s => SameDeviceId(s.Uuid, sub.Uuid)) == true) return true;
        }
        return false;
    }

    internal async Task<bool> ForgetSubAsync(string ip, string subUuid)
    {
        var body = new JsonObject { ["uuid"] = subUuid };
        if (!CommandSucceeded(await SendToDeviceAsync(ip, "multiroom:subwooferForget:" + body.ToJsonString()).ConfigureAwait(false))) return false;
        var paired = await GetPairedSubsAsync(ip).ConfigureAwait(false);
        return paired?.Any(s => s.Uuid.Equals(subUuid, StringComparison.OrdinalIgnoreCase)) != true;
    }
}
