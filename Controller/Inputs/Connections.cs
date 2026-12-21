using System.Text.Json;

namespace WiimControl;

sealed record InputConnection(string Mode, string Name, bool? Cable, string? Signal, bool? Arc);

sealed partial class WiimController
{
    internal const string SignalPlaying = "playing";
    internal const string SignalSilent = "nosound";
    internal const string SignalChecking = "detecting";

    internal async Task<List<InputConnection>?> GetInputConnectionsAsync(string ip)
    {
        var cables = SendToDeviceAsync(ip, "getTotalAudioInsertState");
        var signals = SendToDeviceAsync(ip, "getAudioInputStreamState");
        var arc = SendToDeviceAsync(ip, "getHdmiArcState");
        await Task.WhenAll(cables, signals, arc).ConfigureAwait(false);
        return ParseInputConnections(cables.Result, signals.Result, arc.Result);
    }

    internal static List<InputConnection>? ParseInputConnections(string? cablesJson, string? signalsJson, string? arcJson)
    {
        var modes = new List<string>();
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var cables = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var signals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var arcs = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        void Note(string mode)
        {
            if (!modes.Contains(mode, StringComparer.OrdinalIgnoreCase)) modes.Add(mode);
        }
        foreach (var item in JsonItems(cablesJson, "input"))
        {
            string mode = Prop(item, "audioIOModeName").ToString();
            if (mode.Length == 0) continue;
            Note(mode);
            if (Prop(item, "devName").ToString() is { Length: > 0 } name) names[mode] = name;
            cables[mode] = Prop(item, "insert").ToString() == "1";
        }
        foreach (var item in JsonItems(signalsJson, null))
        {
            string mode = Prop(item, "modeName").ToString();
            if (mode.Length == 0) continue;
            Note(mode);
            if (Prop(item, "contentEnable").ToString() == "1" && Prop(item, "contentStatus").ToString() is { Length: > 0 } status) signals[mode] = status;
        }
        foreach (var item in JsonItems(arcJson, null))
        {
            string mode = Prop(item, "modeName").ToString();
            if (mode.Length == 0) continue;
            Note(mode);
            arcs[mode] = Prop(item, "ARCStatus").ToString() == "1";
        }
        if (modes.Count == 0) return null;
        return modes.Select(m => new InputConnection(m, names.GetValueOrDefault(m, string.Empty),
            cables.TryGetValue(m, out bool cable) ? cable : null, signals.GetValueOrDefault(m),
            arcs.TryGetValue(m, out bool arc) ? arc : null)).ToList();
    }

    private static List<JsonElement> JsonItems(string? json, string? property)
    {
        try
        {
            using var doc = JsonDocument.Parse(json ?? string.Empty);
            var list = property == null ? doc.RootElement : Prop(doc.RootElement, property);
            return list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Select(e => e.Clone()).ToList() : [];
        }
        catch (JsonException) { return []; }
    }

    internal static bool ArcMissing(InputConnection connection) => connection.Arc == false && connection.Cable != false;

    internal string ArcName(string ip) => IsWiimBar(_deviceProjects.GetValueOrDefault(ip)) ? "eARC" : "ARC";

    internal async Task<bool?> HdmiArcConnectedAsync(string ip) =>
        ParseInputConnections(null, null, await SendToDeviceAsync(ip, "getHdmiArcState").ConfigureAwait(false))?
            .FirstOrDefault(c => c.Mode.Equals("HDMI", StringComparison.OrdinalIgnoreCase))?.Arc;
}
