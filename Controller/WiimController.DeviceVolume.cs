namespace WiimControl;

sealed partial class WiimController
{
    private async Task<DeviceVolume?> TryUpnpVolumeReadAsync(string ip)
    {
        string url = await GetRenderingControlUrlAsync(ip).ConfigureAwait(false);
        var volume = Upnp.CallAsync(url, RenderingControlService, "GetVolume", ("InstanceID", "0"), ("Channel", "Master"));
        var mute = Upnp.CallAsync(url, RenderingControlService, "GetMute", ("InstanceID", "0"), ("Channel", "Master"));
        await Task.WhenAll(volume, mute).ConfigureAwait(false);
        if (!int.TryParse(Child(volume.Result, "CurrentVolume"), out int level)) return null;
        string muted = Child(mute.Result, "CurrentMute");
        if (muted.Length == 0) return null;
        if (ip == _deviceIp) OnWiimRequestSucceeded();
        return new DeviceVolume(Math.Clamp(level, 0, 100), muted is "1" or "true");
    }

    private async Task<bool> TryUpnpMuteAsync(string ip, bool muted)
    {
        var reply = await Upnp.CallAsync(await GetRenderingControlUrlAsync(ip).ConfigureAwait(false), RenderingControlService, "SetMute",
            ("InstanceID", "0"), ("Channel", "Master"), ("DesiredMute", muted ? "1" : "0")).ConfigureAwait(false);
        if (reply == null) return false;
        if (ip == _deviceIp) OnWiimRequestSucceeded();
        return true;
    }

    internal async Task<DeviceVolume?> GetDeviceVolumeAsync(string ip)
    {
        if (await TryUpnpVolumeReadAsync(ip).ConfigureAwait(false) is { } fast) return fast;
        var json = await SendToDeviceAsync(ip, "getPlayerStatus").ConfigureAwait(false);
        if (!int.TryParse(JsonField(json, "vol"), out int volume)) return null;
        return new DeviceVolume(Math.Clamp(volume, 0, 100), JsonField(json, "mute") == "1");
    }

    private static readonly TimeSpan UpnpVolumeGroupAge = TimeSpan.FromSeconds(60);
    private bool _volumeGroupRefresh;
    private bool _upnpGroupVolume;

    internal bool UpnpGroupVolume
    {
        get => _upnpGroupVolume;
        set
        {
            if (_upnpGroupVolume == value) return;
            _upnpGroupVolume = value;
            SaveConfig();
        }
    }

    private bool UpnpVolumeSafe(string ip)
    {
        if (_upnpGroupVolume) return true;
        if (_multiroomCache is { } groups && DateTime.UtcNow - _multiroomCacheTime < UpnpVolumeGroupAge)
            return groups.MemberCount(ip) == 0 && groups.OthersOf(ip).Count == 0;
        if (!_volumeGroupRefresh)
        {
            _volumeGroupRefresh = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
            {
                try { await GetMultiroomSnapshotAsync(); }
                catch (Exception ex) { ErrorLog.Unexpected("Volume groups", ex); }
                finally { _volumeGroupRefresh = false; }
            });
        }
        return false;
    }

    private async Task<bool> TryUpnpVolumeAsync(string ip, int volume)
    {
        if (!UpnpVolumeSafe(ip)) return false;
        var reply = await Upnp.CallAsync(await GetRenderingControlUrlAsync(ip).ConfigureAwait(false), RenderingControlService, "SetVolume",
            ("InstanceID", "0"), ("Channel", "Master"), ("DesiredVolume", volume.ToString(System.Globalization.CultureInfo.InvariantCulture))).ConfigureAwait(false);
        if (reply == null) return false;
        if (ip == _deviceIp) OnWiimRequestSucceeded();
        return true;
    }

    internal async Task<bool> SetDeviceVolumeAsync(string ip, int volume)
    {
        volume = Math.Clamp(volume, 0, 100);
        bool ok = await TryUpnpVolumeAsync(ip, volume).ConfigureAwait(false) ||
                  CommandSucceeded(await SendToDeviceAsync(ip, $"setPlayerCmd:vol:{volume}").ConfigureAwait(false));
        if (ok && ip == _cachedIp && _cachedVolume != null) _cachedVolume = volume;
        if (ok) NoteVolumeForLoudness(ip, volume);
        return ok;
    }

    internal async Task<bool> SetDeviceMuteAsync(string ip, bool muted)
    {
        bool ok = await TryUpnpMuteAsync(ip, muted).ConfigureAwait(false) ||
                  CommandSucceeded(await SendToDeviceAsync(ip, $"setPlayerCmd:mute:{(muted ? 1 : 0)}").ConfigureAwait(false));
        if (ok && ip == _cachedIp && _cachedMuted != null) _cachedMuted = muted;
        return ok;
    }
}
