using System.Security.Cryptography;
using System.Text;

namespace WiimControl;

sealed class MusicFolderServer : IDisposable
{
    private readonly MusicLibrary _library;
    private readonly MusicEvents _events;
    private readonly MusicHttp _http;
    private readonly MusicSsdp? _ssdp;
    private readonly string _name;

    public event Action<MusicTrack>? Playing;

    public string Udn { get; }
    public int Port => _http.Port;

    public MusicFolderServer(MusicLibrary library, string name, string version, byte[] icon, int port, bool announce = true)
    {
        _library = library;
        _name = name;
        Udn = UdnOf(Environment.MachineName, Environment.UserName);
        _events = new MusicEvents(() => library.UpdateId);
        string description = MusicDescription.ServerXml(name, Udn, version);
        _http = new MusicHttp(port, () => library.Catalog, () => library.UpdateId, () => description, icon, _events);
        _http.Playing += track => Playing?.Invoke(track);
        _library.Changed += _events.MusicChanged;
        if (announce) _ssdp = new MusicSsdp(Udn, Port);
    }

    internal static string UdnOf(string machine, string user)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"Wiim Control music folders\n{machine}\n{user}")).AsSpan(0, 16).ToArray();
        return "uuid:" + new Guid(bytes);
    }

    public MediaServer? AsMediaServer() => MusicSsdp.HomeAddresses().FirstOrDefault()?.ToString() is { } address
        ? new MediaServer(_name, Udn, $"http://{address}:{Port}{MusicDescription.DirectoryControl}", $"http://{address}:{Port}{MusicDescription.IconPath}", OnThisComputer: true)
        : null;

    public void Dispose()
    {
        _library.Changed -= _events.MusicChanged;
        _ssdp?.Dispose();
        _http.Dispose();
        _events.Dispose();
    }
}
