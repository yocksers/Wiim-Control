using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace WiimControl;

sealed class MusicSsdp : IDisposable
{
    internal const string ServerName = "WiimControl/1.0 UPnP/1.0 DLNADOC/1.50";
    private const int SsdpPort = 1900;
    private const int MaxAgeSeconds = 1800;
    private static readonly IPAddress Group = IPAddress.Parse("239.255.255.250");
    private static readonly TimeSpan RepeatEvery = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan NetworkSettle = TimeSpan.FromSeconds(3);
    private static readonly string[] Types = ["upnp:rootdevice", string.Empty, MusicDescription.ServerType, MusicDescription.DirectoryType, MusicDescription.ConnectionType];

    private readonly string _udn;
    private readonly int _port;
    private readonly object _gate = new();
    private readonly Timer _repeat;
    private readonly Timer _restart;
    private Socket? _socket;
    private List<IPAddress> _addresses = [];
    private CancellationTokenSource _stop = new();
    private bool _disposed;

    public MusicSsdp(string udn, int port)
    {
        (_udn, _port) = (udn, port);
        _repeat = new Timer(_ => Announce(alive: true), null, RepeatEvery, RepeatEvery);
        _restart = new Timer(_ => Restart(), null, Timeout.Infinite, Timeout.Infinite);
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        Task.Run(Restart);
    }

    internal static List<IPAddress> HomeAddresses()
    {
        var (lan, other) = Upnp.LocalAddresses();
        return (lan.Count > 0 ? lan : other).Where(MusicHttp.IsHomeAddress).ToList();
    }

    private void OnNetworkChanged(object? sender, EventArgs e)
    {
        lock (_gate) if (!_disposed) _restart.Change(NetworkSettle, Timeout.InfiniteTimeSpan);
    }

    private void Restart()
    {
        lock (_gate)
        {
            if (_disposed) return;
            var addresses = HomeAddresses();
            if (_socket != null && addresses.SequenceEqual(_addresses)) return;
            Close();
            _addresses = addresses;
            _stop = new CancellationTokenSource();
            try
            {
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                socket.Bind(new IPEndPoint(IPAddress.Any, SsdpPort));
                foreach (var address in addresses)
                {
                    try { socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(Group, address)); }
                    catch (SocketException) { }
                }
                _socket = socket;
                _ = ListenAsync(socket, _stop.Token);
            }
            catch (SocketException ex) { ErrorLog.Write("Music server discovery", ex); }
        }
        Announce(alive: true);
    }

    private static string Name(string type, string udn) => type.Length == 0 ? udn : $"{udn}::{type}";

    private string Location(IPAddress address) => $"http://{address}:{_port}{MusicDescription.DescriptionPath}";

    private void Announce(bool alive)
    {
        List<IPAddress> addresses;
        lock (_gate) addresses = [.. _addresses];
        foreach (var address in addresses)
        {
            try
            {
                using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.Bind(new IPEndPoint(address, 0));
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, address.GetAddressBytes());
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 4);
                for (int time = 0; time < 2; time++)
                    foreach (string type in Types)
                    {
                        string message = $"NOTIFY * HTTP/1.1\r\nHOST: {Group}:{SsdpPort}\r\n" +
                            (alive ? $"CACHE-CONTROL: max-age={MaxAgeSeconds}\r\nLOCATION: {Location(address)}\r\nSERVER: {ServerName}\r\n" : string.Empty) +
                            $"NT: {(type.Length == 0 ? _udn : type)}\r\nNTS: ssdp:{(alive ? "alive" : "byebye")}\r\nUSN: {Name(type, _udn)}\r\n\r\n";
                        socket.SendTo(Encoding.ASCII.GetBytes(message), new IPEndPoint(Group, SsdpPort));
                    }
            }
            catch (SocketException) { }
        }
    }

    private async Task ListenAsync(Socket socket, CancellationToken token)
    {
        var buffer = new byte[4096];
        while (!token.IsCancellationRequested)
        {
            try
            {
                var received = await socket.ReceiveFromAsync(buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), token).ConfigureAwait(false);
                if (received.RemoteEndPoint is IPEndPoint from && MusicHttp.IsHomeAddress(from.Address))
                    foreach (string reply in Replies(Encoding.ASCII.GetString(buffer, 0, received.ReceivedBytes), from.Address))
                        await socket.SendToAsync(Encoding.ASCII.GetBytes(reply), SocketFlags.None, from, token).ConfigureAwait(false);
            }
            catch (SocketException) when (!token.IsCancellationRequested) { await Task.Delay(50, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException) { return; }
        }
    }

    internal static IEnumerable<string> Wanted(string message, string udn)
    {
        var lines = message.Split("\r\n");
        if (!lines[0].StartsWith("M-SEARCH ", StringComparison.Ordinal)) return [];
        string Header(string name) => lines.FirstOrDefault(l => l.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase)) is { } line ? line[(name.Length + 1)..].Trim() : string.Empty;
        if (!Header("MAN").Contains("ssdp:discover", StringComparison.OrdinalIgnoreCase)) return [];
        string target = Header("ST");
        return target == "ssdp:all" ? Types : target.Equals(udn, StringComparison.OrdinalIgnoreCase) ? [string.Empty] : Types.Where(t => t.Length > 0 && t == target);
    }

    private IEnumerable<string> Replies(string message, IPAddress from)
    {
        var types = Wanted(message, _udn).ToList();
        if (types.Count == 0) return [];
        string? near = WiimController.LocalAddressFor(from.ToString());
        List<IPAddress> addresses;
        lock (_gate) addresses = _addresses;
        var local = addresses.FirstOrDefault(a => a.ToString() == near) ?? addresses.FirstOrDefault();
        if (local == null) return [];
        return types.Select(type => string.Create(CultureInfo.InvariantCulture,
            $"HTTP/1.1 200 OK\r\nCACHE-CONTROL: max-age={MaxAgeSeconds}\r\nDATE: {DateTime.UtcNow:R}\r\nEXT:\r\nLOCATION: {Location(local)}\r\nSERVER: {ServerName}\r\nST: {(type.Length == 0 ? _udn : type)}\r\nUSN: {Name(type, _udn)}\r\nCONTENT-LENGTH: 0\r\n\r\n"));
    }

    private void Close()
    {
        _stop.Cancel();
        _socket?.Dispose();
        _socket = null;
    }

    public void Dispose()
    {
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        _repeat.Dispose();
        Announce(alive: false);
        lock (_gate)
        {
            _disposed = true;
            _restart.Dispose();
            Close();
        }
    }
}
