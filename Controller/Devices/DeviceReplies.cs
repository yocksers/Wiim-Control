using System.Text.Json;

namespace WiimControl;

sealed partial class WiimController
{
    private static string? JsonField(string? json, string name)
    {
        if (json == null) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(name, out var p)
                ? p.ToString()
                : null;
        }
        catch (JsonException) { return null; }
    }

    internal static List<(string Ip, string Uuid, int? Channel)> ParseSlaveList(string? json)
    {
        var result = new List<(string, string, int?)>();
        if (json == null) return result;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("slave_list", out var list) ||
                list.ValueKind != JsonValueKind.Array) return result;
            foreach (var s in list.EnumerateArray())
            {
                string ip = s.TryGetProperty("ip", out var ipProp) ? ipProp.ToString() : string.Empty;
                string uuid = s.TryGetProperty("uuid", out var uuidProp) ? NormalizeUuid(uuidProp.ToString()) : string.Empty;
                int? channel = s.TryGetProperty("channel", out var channelProp) && int.TryParse(channelProp.ToString(), out int c) ? c : null;
                result.Add((ip, uuid, channel));
            }
        }
        catch (JsonException) { }
        return result;
    }

    private static string NormalizeUuid(string? uuid) =>
        new string((uuid ?? string.Empty).Replace("uuid:", "", StringComparison.OrdinalIgnoreCase)
            .Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();

    private static bool SameUuid(string a, string b) =>
        a.Length > 0 && b.Length > 0 && (a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal));

    private static readonly Dictionary<string, string> ModelNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["WiiM_Amp_4layer"] = "WiiM Amp",
        ["WiiM_AMP"] = "WiiM Amp",
        ["WiiM_Amp_Pro"] = "WiiM Amp Pro",
        ["WiiM_Amp_Ultra"] = "WiiM Amp Ultra",
        ["WiiM_Pro_with_gc4a"] = "WiiM Pro",
        ["WiiM_Pro_Plus"] = "WiiM Pro Plus",
        ["Muzo_Mini"] = "WiiM Mini",
        ["WiiM_Mini"] = "WiiM Mini",
        ["WiiM_Ultra"] = "WiiM Ultra",
        ["WiiM_Sound"] = "WiiM Sound",
        ["WiiM_CI_MOD_S"] = "WiiM CI MOD S",
        ["WiiM_CI_MOD_A80"] = "WiiM CI MOD A80",
        ["WiiM_Bar"] = "WiiM Bar",
        ["WiiM_Bar_CN"] = "WiiM Bar",
        ["WiiM_Bar_Demo"] = "WiiM Bar",
        ["WiiM_Sub_Pro"] = "WiiM Sub Pro",
        ["AudioPro_A10MKII_WiiM"] = "Audio Pro A10 MkII",
        ["AudioPro_A10MKII_W"] = "Audio Pro A10 MkII W",
        ["AudioPro_A10MKII"] = "Audio Pro A10 MkII",
        ["AudioPro_C10MKII_WiiM"] = "Audio Pro C10 MkII",
        ["AudioPro_C10MKII_W"] = "Audio Pro C10 MkII W",
        ["AudioPro_C10MKII"] = "Audio Pro C10 MkII",
        ["WiiM_SUB"] = "WiiM Sub Pro",
        ["WiiM_Sound_Lite"] = "WiiM Sound Lite",
        ["WiiM_SoundLite_Demo"] = "WiiM Sound Lite",
        ["WiiM_Sound_Lite_CN"] = "WiiM Sound Lite",
        ["WiiM_Sound_Lite_V2"] = "WiiM Sound Lite",
        ["WiiM_Ultra_X"] = "WiiM Ultra X",
        ["WiiM_Ultimate"] = "WiiM Ultimate",
        ["WiiM_Light"] = "WiiM Light",
        ["AudioPro_A15_W"] = "Audio Pro A15 W",
        ["AudioPro_A28_W"] = "Audio Pro A28 W",
        ["AudioPro_A38_W"] = "Audio Pro A38 W",
        ["AudioPro_A48_W"] = "Audio Pro A48 W",
        ["AudioPro_C5_W"] = "Audio Pro C5 W",
        ["AudioPro_C20_W"] = "Audio Pro C20 W",
        ["AudioPro_D2_W"] = "Audio Pro D-2 W",
        ["Stream_Box_E"] = "Stream Box E",
        ["Wireless_Box_E"] = "Wireless Box E"
    };

    private static readonly Dictionary<string, string> ProjectCodes = new()
    {
        ["106"] = "WiiM_Light", ["143"] = "WiiM_Pro_with_gc4a", ["200"] = "WiiM_Sound_Lite_V2", ["208"] = "WiiM_Pro_Plus", ["216"] = "WiiM_AMP",
        ["220"] = "WiiM_Ultra", ["221"] = "WiiM_CI_MOD_S", ["222"] = "WiiM_CI_MOD_A80", ["223"] = "WiiM_Amp_Pro", ["225"] = "AudioPro_A10MKII_WiiM",
        ["226"] = "AudioPro_C10MKII_WiiM", ["227"] = "WiiM_Amp_4layer", ["228"] = "Stream_Box_E", ["229"] = "Wireless_Box_E", ["232"] = "WiiM_Amp_Ultra",
        ["233"] = "WiiM_Sub_Pro", ["234"] = "AudioPro_C5_W", ["235"] = "AudioPro_A28_W", ["236"] = "AudioPro_A38_W", ["237"] = "AudioPro_A48_W",
        ["238"] = "AudioPro_C20_W", ["240"] = "WiiM_Sound", ["241"] = "AudioPro_A15_W", ["242"] = "AudioPro_D2_W", ["243"] = "AudioPro_A10MKII_W",
        ["244"] = "AudioPro_C10MKII_W", ["245"] = "WiiM_Bar", ["247"] = "WiiM_Sound_Lite", ["248"] = "WiiM_Ultra_X", ["253"] = "WiiM_Bar",
        ["254"] = "WiiM_Sound_Lite", ["257"] = "WiiM_Ultra"
    };

    internal static string? ProjectOf(string? statusEx) => JsonField(statusEx, "project") is { } project ? CanonicalProject(project) : null;

    internal static string CanonicalProject(string? project) =>
        project != null && ProjectCodes.TryGetValue(project.Trim(), out var named) ? named : project ?? string.Empty;

    private static readonly string[] ProjectSuffixes = ["_4layer", "_with_gc4a"];

    internal static string ModelName(string project)
    {
        project = CanonicalProject(project);
        if (ModelNames.TryGetValue(project, out var name)) return name;
        string trimmed = project;
        foreach (var suffix in ProjectSuffixes)
            if (trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) trimmed = trimmed[..^suffix.Length];
        if (trimmed.StartsWith("WiiM_", StringComparison.OrdinalIgnoreCase)) trimmed = "WiiM_" + trimmed[5..];
        return trimmed.Replace('_', ' ').Trim();
    }

    internal static bool IsWiimSub(string? project) =>
        project is { Length: > 0 } && (project.Contains("WiiM_SUB", StringComparison.OrdinalIgnoreCase) ||
                                       project.Contains("WiiM_Sub_Pro", StringComparison.OrdinalIgnoreCase));

    internal static string InputLabel(string input) => input.ToLowerInvariant() switch
    {
        "wifi" => "Wi-Fi",
        "line-in" => "Line in",
        "line-in2" => "Line in 2",
        "auxin" => "Aux in",
        "optical" => "Optical",
        "co-axial" or "coaxial" => "Coaxial",
        "bluetooth" => "Bluetooth",
        "hdmi" => "HDMI",
        "phono" => "Phono",
        "udisk" => "USB drive",
        "pcusb" or "usb" => "USB",
        "usb-in" => "USB in",
        "arc" => "HDMI ARC",
        "dab" => "DAB radio",
        "xlr" => "XLR",
        "rca" => "RCA",
        "optical2" => "Optical 2",
        "co-axial2" => "Coaxial 2",
        _ => input
    };

    private static string RenameKey(string input) => input.ToLowerInvariant() switch
    {
        "usbdac" => "pcusb",
        "coaxial" => "co-axial",
        var key => key
    };
}
