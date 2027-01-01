using System.Collections.Concurrent;
using System.Globalization;
using System.Xml.Linq;

namespace WiimControl;

sealed partial class WiimController
{
    private const int OtherDeviceMode = 10;
    private const int DefaultVolumeMax = 100;
    private readonly List<UpnpRenderer> _otherDevices = [];
    private readonly ConcurrentDictionary<string, (string Url, string Service)> _otherServices = new();
    private readonly ConcurrentDictionary<string, int> _otherVolumeMax = new();

    private bool _allowOtherDevices;

    internal IReadOnlyList<UpnpRenderer> OtherDevices => _allowOtherDevices ? _otherDevices : [];

    internal bool AllowOtherDevices
    {
        get => _allowOtherDevices;
        set
        {
            if (_allowOtherDevices == value) return;
            _allowOtherDevices = value;
            if (!value)
            {
                bool wasActive = IsOtherDevice(_deviceIp);
                foreach (var other in _otherDevices.ToList())
                {
                    CloseMiniPlayer(other.Ip);
                    RemoveOtherDevice(other.Ip);
                    _deviceModels.TryRemove(other.Ip, out _);
                }
                if (wasActive)
                {
                    if (_knownDevices.FirstOrDefault() is { Ip: not null } first) SwitchDevice(first);
                    else
                    {
                        _deviceIp = string.Empty;
                        _deviceUuid = string.Empty;
                        UseOutputsOfActiveDevice();
                    }
                }
            }
            SaveConfig();
            RefreshDeviceStatusUi();
            _settingsWindow?.OnDevicesAdded();
        }
    }

    private void LoadAllowOtherDevices(string value) => _allowOtherDevices = IsWord(value, "true");

    private List<string> _deviceOrder = [];

    internal List<KnownDevice> AllDevices
    {
        get
        {
            List<KnownDevice> all = [.. _knownDevices, .. OtherDevices.Select(o => o.AsKnown)];
            if (_deviceOrder.Count == 0) return all;
            int Rank(KnownDevice d) => _deviceOrder.IndexOf(d.Ip) is >= 0 and var i ? i : _deviceOrder.Count;
            return all.Select((d, i) => (Device: d, Index: i)).OrderBy(x => Rank(x.Device)).ThenBy(x => x.Index).Select(x => x.Device).ToList();
        }
    }

    internal bool IsOtherDevice(string? ip) => !string.IsNullOrEmpty(ip) && _otherDevices.Any(o => o.Ip == ip);

    internal DeviceKind KindOf(string? ip) => IsOtherDevice(ip) ? DeviceKind.Upnp : DeviceKind.Wiim;

    internal DeviceAbilities AbilitiesOf(string? ip) => IsDenon(ip) ? DeviceAbilities.Denon : DeviceAbilities.Of(KindOf(ip));

    internal UpnpRenderer? OtherDevice(string ip) => _otherDevices.FirstOrDefault(o => o.Ip == ip);

    private string SerializeOtherDevices() =>
        string.Join('\u0002', _otherDevices.Select(o => string.Join('\u0001', o.Name, o.Ip, o.Udn, o.Location, o.Manufacturer, o.Model)));

    private void ParseOtherDevices(string value)
    {
        _otherDevices.Clear();
        foreach (var parts in value.Split('\u0002', StringSplitOptions.RemoveEmptyEntries).Select(entry => entry.Split('\u0001')))
            if (parts.Length == 6 && parts[1].Length > 0 && parts[3].Length > 0)
                _otherDevices.Add(new UpnpRenderer(parts[0], parts[1], parts[2], parts[3], parts[4], parts[5]));
        foreach (var other in _otherDevices) NoteOtherModel(other);
    }

    private void NoteOtherModel(UpnpRenderer other)
    {
        if (other.Description.Length > 0) _deviceModels[other.Ip] = other.Description;
    }

    internal async Task<DiscoveryResult> DiscoverNewDevicesAsync()
    {
        DiscoveryResult found;
        try { found = await WiimDiscovery.DiscoverAllAsync(TimeSpan.FromSeconds(3)); }
        catch (Exception) { found = new DiscoveryResult([], []); }
        var moves = new Dictionary<string, string>();
        var wiims = new List<KnownDevice>();
        foreach (var d in found.Wiims)
        {
            int known = d.Uuid.Length > 0 ? _knownDevices.FindIndex(k => SameDeviceId(k.Uuid, d.Uuid)) : -1;
            if (known >= 0)
            {
                if (_knownDevices[known].Ip != d.Ip) moves[_knownDevices[known].Ip] = d.Ip;
                continue;
            }
            if (_knownDevices.Any(k => k.Ip == d.Ip) || moves.ContainsValue(d.Ip) || wiims.Any(w => w.Ip == d.Ip)) continue;
            wiims.Add(d);
        }
        bool moved = ApplyAddressMoves(moves);
        bool relocated = RelocateOtherDevices(found.Others);
        if (moved || relocated)
        {
            SaveConfig();
            RefreshDeviceStatusUi();
        }
        var others = !_allowOtherDevices ? [] : found.Others
            .Where(o => !_otherDevices.Any(k => k.Ip == o.Ip || o.Udn.Length > 0 && k.Udn == o.Udn) && !_knownDevices.Any(k => k.Ip == o.Ip))
            .ToList();
        return new DiscoveryResult(wiims, others);
    }

    internal async Task<int?> DiscoverAndChooseAsync(Avalonia.Controls.Window? owner)
    {
        var found = await DiscoverNewDevicesAsync();
        if (found.Wiims.Count == 0 && found.Others.Count == 0) return 0;
        if (await DeviceDiscoveryDialog.ChooseAsync(owner, found, UiScale) is not { } chosen || chosen.Wiims.Count + chosen.Others.Count == 0) return null;
        return AddDiscoveredDevices(chosen.Wiims, chosen.Others);
    }

    internal static string DiscoveryMessage(int added) =>
        added > 0 ? $"Added {added} device{(added == 1 ? "" : "s")}" : "No new devices found";

    private bool RelocateOtherDevices(List<UpnpRenderer> found)
    {
        bool changed = false;
        for (int i = 0; i < _otherDevices.Count; i++)
        {
            var known = _otherDevices[i];
            if (known.Udn.Length == 0 || found.FirstOrDefault(f => f.Udn == known.Udn) is not { } now) continue;
            if (now.Ip == known.Ip && now.Location == known.Location) continue;
            ForgetOtherServices(known.Ip);
            if (now.Ip != known.Ip && _deviceIp == known.Ip) _deviceIp = now.Ip;
            _otherDevices[i] = known with { Ip = now.Ip, Location = now.Location };
            changed = true;
        }
        return changed;
    }

    internal int AddDiscoveredDevices(IEnumerable<KnownDevice> wiims, IEnumerable<UpnpRenderer> others)
    {
        int added = 0;
        foreach (var d in wiims)
        {
            if (_knownDevices.Any(k => k.Ip == d.Ip) || IsOtherDevice(d.Ip)) continue;
            _knownDevices.Add(d);
            added++;
        }
        foreach (var o in others)
        {
            if (_knownDevices.Any(k => k.Ip == o.Ip) || IsOtherDevice(o.Ip)) continue;
            _otherDevices.Add(o);
            NoteOtherModel(o);
            added++;
        }
        if (added == 0) return 0;
        if (string.IsNullOrEmpty(_deviceIp) && AllDevices.FirstOrDefault() is { Ip: not null } first) SwitchDevice(first);
        SaveConfig();
        RefreshDeviceStatusUi();
        _settingsWindow?.OnDevicesAdded();
        _ = FillMissingDeviceIdsAsync();
        return added;
    }

    private void RemoveOtherDevice(string ip)
    {
        _otherDevices.RemoveAll(o => o.Ip == ip);
        EndOtherQueue(ip);
        ForgetOtherServices(ip);
        ForgetDenon(ip);
    }

    private void ForgetOtherServices(string ip)
    {
        foreach (var key in _otherServices.Keys.Where(k => k.StartsWith(ip + "|", StringComparison.Ordinal)).ToList())
            _otherServices.TryRemove(key, out _);
        _otherVolumeMax.TryRemove(ip, out _);
    }

    private async Task<(string Url, string Service)?> OtherServiceAsync(string ip, string kind)
    {
        string key = $"{ip}|{kind}";
        if (_otherServices.TryGetValue(key, out var cached)) return cached;
        if (OtherDevice(ip) is not { } device || !Uri.TryCreate(device.Location, UriKind.Absolute, out var location)) return null;
        try
        {
            var doc = XDocument.Parse(await Upnp.Http.GetStringAsync(location).ConfigureAwait(false));
            var ns = doc.Root?.GetDefaultNamespace() ?? XNamespace.None;
            var baseUri = doc.Root?.Element(ns + "URLBase")?.Value is { Length: > 0 } urlBase && Uri.TryCreate(urlBase, UriKind.Absolute, out var b) ? b : location;
            var renderer = doc.Descendants(ns + "device")
                .FirstOrDefault(d => (d.Element(ns + "deviceType")?.Value ?? string.Empty).Contains(":MediaRenderer:", StringComparison.Ordinal));
            foreach (var service in renderer?.Element(ns + "serviceList")?.Elements(ns + "service") ?? [])
            {
                string type = service.Element(ns + "serviceType")?.Value ?? string.Empty;
                if (!type.Contains($":{kind}:", StringComparison.Ordinal) || service.Element(ns + "controlURL")?.Value is not { Length: > 0 } control) continue;
                var found = (new Uri(baseUri, control).ToString(), type);
                _otherServices[key] = found;
                if (kind == "RenderingControl" && service.Element(ns + "SCPDURL")?.Value is { Length: > 0 } scpd)
                    _ = ReadVolumeRangeAsync(ip, new Uri(baseUri, scpd));
                return found;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Xml.XmlException or UriFormatException) { }
        return null;
    }

    private async Task ReadVolumeRangeAsync(string ip, Uri scpd)
    {
        try
        {
            var doc = XDocument.Parse(await Upnp.Http.GetStringAsync(scpd).ConfigureAwait(false));
            var volume = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "stateVariable" &&
                e.Elements().Any(n => n.Name.LocalName == "name" && n.Value == "Volume"));
            var maximum = volume?.Descendants().FirstOrDefault(e => e.Name.LocalName == "maximum")?.Value;
            if (int.TryParse(maximum, NumberStyles.Integer, CultureInfo.InvariantCulture, out int max) && max > 0) _otherVolumeMax[ip] = max;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Xml.XmlException) { }
    }

    private int OtherVolumeMax(string ip) => _otherVolumeMax.GetValueOrDefault(ip, DefaultVolumeMax);

    private async Task<(string Url, string Service)> RenderingControlFor(string ip) =>
        IsOtherDevice(ip) && await OtherServiceAsync(ip, "RenderingControl").ConfigureAwait(false) is { } other
            ? other
            : (await GetRenderingControlUrlAsync(ip).ConfigureAwait(false), RenderingControlService);

    private int FromDeviceVolume(string ip, int level)
    {
        int max = IsOtherDevice(ip) ? OtherVolumeMax(ip) : DefaultVolumeMax;
        return max == DefaultVolumeMax ? level : (int)Math.Round(level * 100.0 / max);
    }

    private int ToDeviceVolume(string ip, int volume)
    {
        int max = IsOtherDevice(ip) ? OtherVolumeMax(ip) : DefaultVolumeMax;
        return max == DefaultVolumeMax ? volume : (int)Math.Round(volume * max / 100.0);
    }

    private async Task<XElement?> OtherTransportAsync(string ip, string action, params (string Name, string Value)[] args)
    {
        if (await OtherServiceAsync(ip, "AVTransport").ConfigureAwait(false) is not { } transport) return null;
        return await Upnp.CallAsync(transport.Url, transport.Service, action, [("InstanceID", "0"), .. args]).ConfigureAwait(false);
    }

    private async Task<DeviceStatus?> OtherStatusAsync(string ip)
    {
        await ProbeDenonAsync(ip).ConfigureAwait(false);
        if (IsDenon(ip) && await DenonStatusAsync(ip).ConfigureAwait(false) is { } denon) return denon;
        return await UpnpStatusAsync(ip).ConfigureAwait(false);
    }

    private async Task<DeviceStatus?> UpnpStatusAsync(string ip)
    {
        var infoTask = OtherTransportAsync(ip, "GetTransportInfo");
        var positionTask = OtherTransportAsync(ip, "GetPositionInfo");
        var volumeTask = TryUpnpVolumeReadAsync(ip);
        var at = DateTime.UtcNow;
        await Task.WhenAll(infoTask, positionTask, volumeTask).ConfigureAwait(false);
        if (infoTask.Result == null && volumeTask.Result == null)
        {
            ForgetOtherServices(ip);
            return null;
        }
        string state = Child(infoTask.Result, "CurrentTransportState") switch
        {
            "PLAYING" => "play",
            "PAUSED_PLAYBACK" or "PAUSED_RECORDING" => "pause",
            "TRANSITIONING" => "load",
            "STOPPED" => "stop",
            _ => "none"
        };
        var position = positionTask.Result;
        var track = Didl.Parse(Child(position, "TrackMetaData"))?.FirstOrDefault();
        if ((track == null || track.Title.Length == 0) && OtherQueueTrack(ip, Child(position, "TrackURI")) is { } queued)
            track = new MediaEntry(string.Empty, queued.Title, false, null, string.Empty, queued.Artist, queued.Album, queued.ArtUrl, queued.Url,
                queued.ProtocolInfo, queued.Duration);
        if (track == null || track.Title.Length == 0)
        {
            var media = await OtherTransportAsync(ip, "GetMediaInfo").ConfigureAwait(false);
            if (Didl.Parse(Child(media, "CurrentURIMetaData"))?.FirstOrDefault() is { Title.Length: > 0 } current) track = current;
        }
        bool active = state is "play" or "pause" or "load";
        string title = active ? Clean(track?.Title) ?? string.Empty : string.Empty;
        string artist = active ? Clean(track?.Artist) ?? string.Empty : string.Empty;
        string album = active ? Clean(track?.Album) ?? string.Empty : string.Empty;
        string art = active ? AbsoluteArtUrl(ip, track?.ArtUrl) : string.Empty;
        int duration = (int)Didl.ParseDuration(Child(position, "TrackDuration")).TotalMilliseconds;
        int elapsed = (int)Didl.ParseDuration(Child(position, "RelTime")).TotalMilliseconds;
        return new DeviceStatus(volumeTask.Result ?? new DeviceVolume(0, false), state, OtherDeviceMode, title, artist, album,
            TrackArtUrl(art, ip, OtherDeviceMode, title, artist, album), 0, 0, 4,
            active ? Math.Max(0, Math.Min(elapsed, duration > 0 ? duration : elapsed)) : 0, active ? Math.Max(0, duration) : 0) { PositionAt = at };
    }

    private string AbsoluteArtUrl(string ip, string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return string.Empty;
        if (Uri.TryCreate(url, UriKind.Absolute, out var absolute)) return absolute.ToString();
        return OtherDevice(ip) is { } device && Uri.TryCreate(device.Location, UriKind.Absolute, out var location) &&
               Uri.TryCreate(location, url, out var relative) ? relative.ToString() : string.Empty;
    }

    private async Task<string?> OtherCommandAsync(string ip, string command)
    {
        const string player = "setPlayerCmd:";
        if (!command.StartsWith(player, StringComparison.Ordinal)) return null;
        string action = command[player.Length..];
        if (action.StartsWith("play:", StringComparison.Ordinal))
            return await PlayComputerStreamOnOtherAsync(ip, action["play:".Length..]).ConfigureAwait(false) ? "OK" : null;
        string[] parts = action.Split(':');
        if (DenonHttpVolume(ip) && parts[0] is not ("vol" or "mute")) return null;
        if (parts[0] is "next" or "prev" && await OtherQueueStepAsync(ip, parts[0]).ConfigureAwait(false) is { } stepped) return stepped ? "OK" : null;
        if (parts[0] == "stop") NoteOtherStopped(ip);
        bool ok = parts[0] switch
        {
            "vol" when parts.Length == 2 && int.TryParse(parts[1], out int volume) => await TryUpnpVolumeAsync(ip, Math.Clamp(volume, 0, 100)).ConfigureAwait(false),
            "mute" when parts.Length == 2 => await TryUpnpMuteAsync(ip, parts[1] == "1").ConfigureAwait(false),
            "onepause" => await OtherPlayPauseAsync(ip).ConfigureAwait(false),
            "pause" => await OtherPauseAsync(ip).ConfigureAwait(false),
            "resume" or "play" => await OtherTransportAsync(ip, "Play", ("Speed", "1")).ConfigureAwait(false) != null,
            "stop" => await OtherTransportAsync(ip, "Stop").ConfigureAwait(false) != null,
            "next" => await OtherTransportAsync(ip, "Next").ConfigureAwait(false) != null,
            "prev" => await OtherTransportAsync(ip, "Previous").ConfigureAwait(false) != null,
            "seek" when parts.Length == 2 && int.TryParse(parts[1], out int seconds) =>
                await OtherTransportAsync(ip, "Seek", ("Unit", "REL_TIME"), ("Target", FormatSeekTarget(seconds))).ConfigureAwait(false) != null,
            _ => false
        };
        return ok ? "OK" : null;
    }

    private static string FormatSeekTarget(int seconds)
    {
        seconds = Math.Max(0, seconds);
        return string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}");
    }

    private async Task<bool> OtherPauseAsync(string ip) =>
        await OtherTransportAsync(ip, "Pause").ConfigureAwait(false) != null ||
        await OtherTransportAsync(ip, "Stop").ConfigureAwait(false) != null;

    private async Task<bool> OtherPlayPauseAsync(string ip)
    {
        string state = Child(await OtherTransportAsync(ip, "GetTransportInfo").ConfigureAwait(false), "CurrentTransportState");
        return state is "PLAYING" or "TRANSITIONING"
            ? await OtherPauseAsync(ip).ConfigureAwait(false)
            : await OtherTransportAsync(ip, "Play", ("Speed", "1")).ConfigureAwait(false) != null;
    }
}
