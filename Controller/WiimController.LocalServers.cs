using System.Net;
using System.Net.NetworkInformation;

namespace WiimControl;

sealed partial class WiimController
{
    private static readonly TimeSpan OwnAddressesRefresh = TimeSpan.FromMinutes(1);
    private static (DateTime At, HashSet<string> Addresses) _ownAddresses = (DateTime.MinValue, []);

    internal static string ReachableUrl(string url, string? localAddress)
    {
        if (localAddress is not { Length: > 0 } || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || !uri.IsLoopback) return url;
        int start = url.IndexOf("://", StringComparison.Ordinal);
        if (start < 0) return url;
        int end = url.IndexOfAny(['/', '?', '#'], start + 3);
        string port = uri.IsDefaultPort ? string.Empty : ":" + uri.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return $"{uri.Scheme}://{localAddress}{port}{(end < 0 ? string.Empty : url[end..])}";
    }

    internal static QueueTrack ReachableFrom(string deviceIp, QueueTrack track)
    {
        if (!IsLoopbackUrl(track.Url) && !IsLoopbackUrl(track.ArtUrl)) return track;
        string? local = LocalAddressFor(deviceIp);
        return track with { Url = ReachableUrl(track.Url, local), ArtUrl = ReachableUrl(track.ArtUrl, local) };
    }

    private static bool IsLoopbackUrl(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsLoopback;

    private static bool IsThisComputer(string host)
    {
        if (!IPAddress.TryParse(host.Trim('[', ']'), out var address)) return false;
        if (IPAddress.IsLoopback(address)) return true;
        var (at, addresses) = _ownAddresses;
        if (DateTime.UtcNow - at > OwnAddressesRefresh)
        {
            try
            {
                addresses = NetworkInterface.GetAllNetworkInterfaces()
                    .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                    .Select(a => a.Address.ToString())
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
            }
            catch (NetworkInformationException) { addresses = []; }
            _ownAddresses = (DateTime.UtcNow, addresses);
        }
        return addresses.Contains(address.ToString());
    }

    internal static string? ServerPathOf(string trackUri, string serverUrl)
    {
        if (trackUri.StartsWith(serverUrl, StringComparison.OrdinalIgnoreCase)) return trackUri[serverUrl.Length..];
        if (!Uri.TryCreate(serverUrl, UriKind.Absolute, out var server) || !server.IsLoopback ||
            !Uri.TryCreate(trackUri, UriKind.Absolute, out var track) || track.Scheme != server.Scheme || track.Port != server.Port || !IsThisComputer(track.Host))
            return null;
        string start = $"{track.Scheme}://{track.Authority}{server.AbsolutePath.TrimEnd('/')}";
        return trackUri.StartsWith(start, StringComparison.OrdinalIgnoreCase) ? trackUri[start.Length..] : null;
    }
}
