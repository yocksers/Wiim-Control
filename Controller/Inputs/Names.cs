using System.Text.Encodings.Web;
using System.Text.Json;

namespace WiimControl;

sealed partial class WiimController
{
    private static readonly Dictionary<string, string[]> RenameAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["optical"] = ["optical", "SPDIF-In"],
        ["line-in"] = ["line-in", "Line-In"]
    };

    private static readonly JsonSerializerOptions InputNameJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal async Task<Dictionary<string, string>?> ReadInputNamesAsync(string ip)
    {
        var reply = await SendToDeviceAsync(ip, "getModeRename").ConfigureAwait(false);
        if (reply == null || reply.Contains("unknown command", StringComparison.OrdinalIgnoreCase)) return null;
        var names = new Dictionary<string, string>();
        try
        {
            using var doc = JsonDocument.Parse(reply);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                foreach (var p in doc.RootElement.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.String) names[p.Name] = p.Value.GetString() ?? string.Empty;
        }
        catch (JsonException) { }
        CacheInputNames(ip, names);
        return names;
    }

    private void CacheInputNames(string ip, Dictionary<string, string> names)
    {
        var cached = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, text) in names)
            if (text.Trim().Length > 0) cached[RenameKey(key)] = text.Trim();
        lock (_inputRenames) _inputRenames[ip] = (DateTime.UtcNow, cached);
    }

    internal async Task<bool> RenameInputAsync(string ip, string mode, string name)
    {
        if (await ReadInputNamesAsync(ip).ConfigureAwait(false) is not { } names) return false;
        string[] keys = RenameAliases.TryGetValue(mode, out var aliases) ? aliases : [mode];
        foreach (var existing in names.Keys.Where(k => keys.Any(a => a.Equals(k, StringComparison.OrdinalIgnoreCase))).ToList()) names.Remove(existing);
        string value = name.Trim().Length > 0 ? name.Trim() : InputLabel(mode);
        foreach (string key in keys) names[key] = value;
        if (!ReplyIsOk(await SendToDeviceAsync(ip, "setModeRename:" + JsonSerializer.Serialize(names, InputNameJson)).ConfigureAwait(false))) return false;
        var saved = await ReadInputNamesAsync(ip).ConfigureAwait(false);
        if (saved == null) CacheInputNames(ip, names);
        return saved != null && keys.All(k => saved.TryGetValue(k, out var stored) && stored == value);
    }
}
