using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace WiimControl;

internal sealed record DenonInput(string Name, string Code, string Label);

sealed partial class WiimController
{
    private const int DenonMaxVolume = 98;
    private const double DenonZeroDb = 80;
    private static readonly int[] DenonPorts = [8080, 80];
    private static readonly TimeSpan DenonTimeout = TimeSpan.FromSeconds(4);
    private static readonly HttpClient DenonHttp = new() { Timeout = DenonTimeout };

    private sealed record DenonState(bool On, string Input, int Volume, bool Muted);

    private static readonly Dictionary<string, string> DenonCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CBL/SAT"] = "SAT/CBL", ["Media Player"] = "MPLAY", ["Blu-ray"] = "BD", ["GAME1"] = "GAME", ["GAME"] = "GAME", ["TV AUDIO"] = "TV",
        ["NETWORK"] = "NET", ["HEOS Music"] = "NET", ["Online Music"] = "NET", ["Bluetooth"] = "BT", ["Media Server"] = "SERVER",
        ["Internet Radio"] = "IRP", ["USB/IPOD"] = "USB/IPOD"
    };

    private static readonly HashSet<string> DenonNetworkInputs = new(StringComparer.OrdinalIgnoreCase)
    {
        "NET", "NETWORK", "HEOS Music", "Online Music", "SERVER", "Media Server", "IRP", "Internet Radio", "SPOTIFY", "FAVORITES",
        "USB", "USB/IPOD", "IPD", "FLICKR", "PANDORA", "SIRIUSXM", "LASTFM", "TIDAL", "DEEZER", "AMAZON"
    };

    private readonly ConcurrentDictionary<string, string?> _denonBases = new();
    private readonly ConcurrentDictionary<string, List<DenonInput>> _denonInputs = new();
    private readonly ConcurrentDictionary<string, bool> _denonNetwork = new();

    internal bool IsDenon(string? ip) => !string.IsNullOrEmpty(ip) && _denonBases.TryGetValue(ip, out var found) && found != null;

    private bool DenonHttpVolume(string ip) => IsDenon(ip) && !_denonNetwork.GetValueOrDefault(ip);

    private static bool MadeByDenon(UpnpRenderer device) =>
        device.Manufacturer.Contains("Denon", StringComparison.OrdinalIgnoreCase) ||
        device.Manufacturer.Contains("Marantz", StringComparison.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, DateTime> _denonRetryAt = new();
    private static readonly TimeSpan DenonRetry = TimeSpan.FromMinutes(1);

    private async Task ProbeDenonAsync(string ip)
    {
        if (_denonBases.ContainsKey(ip) || _denonRetryAt.TryGetValue(ip, out var retry) && retry > DateTime.UtcNow) return;
        string? found = null;
        if (OtherDevice(ip) is { } device && MadeByDenon(device))
            foreach (int port in DenonPorts)
            {
                string root = $"http://{ip}:{port}";
                try
                {
                    using var response = await DenonHttp.GetAsync($"{root}/goform/Deviceinfo.xml").ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode) continue;
                    if (!(await response.Content.ReadAsStringAsync().ConfigureAwait(false)).Contains("<Device_Info", StringComparison.Ordinal)) continue;
                    found = root;
                    break;
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
            }
        if (found == null && OtherDevice(ip) is { } denon && MadeByDenon(denon))
        {
            _denonRetryAt[ip] = DateTime.UtcNow + DenonRetry;
            return;
        }
        _denonBases[ip] = found;
        if (found != null) Avalonia.Threading.Dispatcher.UIThread.Post(() => _settingsWindow?.OnDevicesAdded());
    }

    private void ForgetDenon(string ip)
    {
        _denonBases.TryRemove(ip, out _);
        _denonInputs.TryRemove(ip, out _);
        _denonNetwork.TryRemove(ip, out _);
        _denonRetryAt.TryRemove(ip, out _);
    }

    private async Task<DenonState?> DenonStateAsync(string ip)
    {
        if (!_denonBases.TryGetValue(ip, out var root) || root == null) return null;
        try
        {
            var doc = XDocument.Parse(await DenonHttp.GetStringAsync($"{root}/goform/formMainZone_MainZoneXmlStatusLite.xml").ConfigureAwait(false));
            string Value(string name) => doc.Root?.Element(name)?.Element("value")?.Value.Trim() ?? string.Empty;
            bool on = Value("Power").Equals("ON", StringComparison.OrdinalIgnoreCase);
            int volume = double.TryParse(Value("MasterVolume"), NumberStyles.Float, CultureInfo.InvariantCulture, out double db)
                ? (int)Math.Round(Math.Clamp(db + DenonZeroDb, 0, DenonMaxVolume))
                : 0;
            return new DenonState(on, Value("InputFuncSelect"), volume, Value("Mute").Equals("on", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Xml.XmlException) { return null; }
    }

    internal async Task<List<DenonInput>?> GetDenonInputsAsync(string ip, bool refresh = false)
    {
        var cached = _denonInputs.GetValueOrDefault(ip);
        if (!refresh && cached != null) return cached;
        if (!_denonBases.TryGetValue(ip, out var root) || root == null) return null;
        const string body = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<tx>\n<cmd id=\"1\">GetRenameSource</cmd>\n<cmd id=\"1\">GetDeletedSource</cmd>\n</tx>\n";
        try
        {
            using var content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
            using var response = await DenonHttp.PostAsync($"{root}/goform/AppCommand.xml", content).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return cached;
            var doc = XDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            var used = doc.Descendants("functiondelete").Elements("list")
                .Select(l => (Name: l.Element("name")?.Value.Trim() ?? string.Empty, Use: l.Element("use")?.Value.Trim()))
                .Where(l => l.Name.Length > 0)
                .ToDictionary(l => l.Name, l => l.Use != "0", StringComparer.OrdinalIgnoreCase);
            var inputs = new List<DenonInput>();
            foreach (var item in doc.Descendants("functionrename").Elements("list"))
            {
                string name = item.Element("name")?.Value.Trim() ?? string.Empty;
                if (name.Length == 0 || name.Equals("SOURCE", StringComparison.OrdinalIgnoreCase)) continue;
                if (used.TryGetValue(name, out bool inUse) && !inUse) continue;
                string label = item.Element("rename")?.Value.Trim() is { Length: > 0 } renamed ? renamed : name;
                inputs.Add(new DenonInput(name, DenonCodes.GetValueOrDefault(name, name.ToUpperInvariant()), label));
            }
            if (inputs.Count == 0) return cached;
            _denonInputs[ip] = inputs;
            return inputs;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Xml.XmlException) { return cached; }
    }

    internal static bool IsDenonInput(DenonInput input, string current) =>
        current.Equals(input.Code, StringComparison.OrdinalIgnoreCase) || current.Equals(input.Name, StringComparison.OrdinalIgnoreCase) ||
        current.Equals(input.Label, StringComparison.OrdinalIgnoreCase) ||
        DenonCodes.TryGetValue(current, out var code) && code.Equals(input.Code, StringComparison.OrdinalIgnoreCase);

    private static bool IsDenonNetworkInput(string current, DenonInput? input) =>
        DenonNetworkInputs.Contains(current) || input != null && DenonNetworkInputs.Contains(input.Code);

    private async Task<bool> DenonCommandAsync(string ip, string command)
    {
        if (!_denonBases.TryGetValue(ip, out var root) || root == null) return false;
        try
        {
            using var response = await DenonHttp.GetAsync($"{root}/goform/formiPhoneAppDirect.xml?{command}").ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return false;
            if (ip == _deviceIp) OnWiimRequestSucceeded();
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return false; }
    }

    internal async Task<bool> SwitchDenonInputAsync(string ip, DenonInput input)
    {
        EndOtherQueue(ip);
        if (!await DenonCommandAsync(ip, "SI" + input.Code).ConfigureAwait(false)) return false;
        _denonNetwork[ip] = DenonNetworkInputs.Contains(input.Code);
        return true;
    }

    private Task<bool> SetDenonVolumeAsync(string ip, int volume) =>
        DenonCommandAsync(ip, "MV" + Math.Clamp(volume, 0, DenonMaxVolume).ToString("00", CultureInfo.InvariantCulture));

    private Task<bool> SetDenonMuteAsync(string ip, bool muted) => DenonCommandAsync(ip, muted ? "MUON" : "MUOFF");

    private async Task<DeviceVolume?> DenonVolumeAsync(string ip) =>
        await DenonStateAsync(ip).ConfigureAwait(false) is { } state ? new DeviceVolume(state.Volume, state.Muted) : null;

    private async Task<DeviceStatus?> DenonStatusAsync(string ip)
    {
        if (await DenonStateAsync(ip).ConfigureAwait(false) is not { } state) return null;
        var inputs = await GetDenonInputsAsync(ip).ConfigureAwait(false) ?? [];
        var input = inputs.FirstOrDefault(i => IsDenonInput(i, state.Input));
        string label = input?.Label ?? state.Input;
        bool network = state.On && IsDenonNetworkInput(state.Input, input);
        _denonNetwork[ip] = network;
        if (network && await UpnpStatusAsync(ip).ConfigureAwait(false) is { } streaming)
            return streaming with { InputLabel = label, PowerOn = true };
        return new DeviceStatus(new DeviceVolume(state.Volume, state.Muted), state.On ? "stop" : "none", OtherDeviceMode,
            state.On ? label : "Standby", string.Empty, string.Empty, string.Empty, 0, 0)
        {
            InputLabel = state.On ? label : "Standby", Transport = false, PowerOn = state.On
        };
    }

    internal async Task<bool> SetPowerAsync(string ip, bool on)
    {
        if (!IsDenon(ip)) return false;
        if (!on) EndOtherQueue(ip);
        return await DenonCommandAsync(ip, on ? "PWON" : "PWSTANDBY").ConfigureAwait(false);
    }
}
