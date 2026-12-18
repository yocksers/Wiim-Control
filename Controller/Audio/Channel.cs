using System.Globalization;

namespace WiimControl;

sealed partial class WiimController
{
    private const string RenderingControlService = "urn:schemas-upnp-org:service:RenderingControl:1";
    internal const int ChannelStereo = 0, ChannelLeft = 1, ChannelRight = 2, ChannelMono = 3;

    private Task<string> GetRenderingControlUrlAsync(string ip) =>
        GetServiceUrlAsync(ip, RenderingControlService, "/upnp/control/rendercontrol1");

    internal async Task<int?> GetChannelAsync(string ip)
    {
        var response = await Upnp.CallAsync(await GetRenderingControlUrlAsync(ip).ConfigureAwait(false), RenderingControlService, "GetChannel",
            ("InstanceID", "0"), ("Channel", "Master")).ConfigureAwait(false);
        return int.TryParse(Child(response, "CurrentChannel"), out int channel) ? channel : null;
    }

    internal static int? ParseChannelMode(string? reply) =>
        int.TryParse(reply?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int mode) && mode is >= ChannelStereo and <= ChannelMono ? mode : null;

    internal async Task<(int? Channel, bool Mono)> GetChannelModeAsync(string ip)
    {
        if (ParseChannelMode(await SendToDeviceAsync(ip, "getChannelMode").ConfigureAwait(false)) is int mode) return (mode, true);
        return (await GetChannelAsync(ip).ConfigureAwait(false), false);
    }

    internal async Task<bool> SetChannelModeAsync(string ip, int channel, bool mono)
    {
        if (!mono) return await SetChannelAsync(ip, channel).ConfigureAwait(false);
        if (!CommandSucceeded(await SendToDeviceAsync(ip, $"setChannelMode:{channel.ToString(CultureInfo.InvariantCulture)}").ConfigureAwait(false))) return false;
        return ParseChannelMode(await SendToDeviceAsync(ip, "getChannelMode").ConfigureAwait(false)) == channel;
    }

    internal async Task<bool> SetChannelAsync(string ip, int channel) =>
        await Upnp.CallAsync(await GetRenderingControlUrlAsync(ip).ConfigureAwait(false), RenderingControlService, "SetChannel",
            ("InstanceID", "0"), ("Channel", "Master"), ("DesiredChannel", channel.ToString(CultureInfo.InvariantCulture))).ConfigureAwait(false) != null;
}
