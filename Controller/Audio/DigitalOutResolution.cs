using System.Globalization;
using System.Text.Json.Nodes;

namespace WiimControl;

sealed record DigitalOutResolution(int Rate, int Bits, bool Fixed);

sealed partial class WiimController
{
    internal const string OpticalOut = "Spdif";
    internal const string CoaxOut = "Coax";
    internal static readonly int[] DigitalOutRates = [44100, 48000, 96000, 192000];
    internal static readonly int[] DigitalOutBits = [16, 24];
    private const string DigitalOutJsonVersion = "1.3";
    private const int DigitalOutCapabilityBit = 0x80000;
    private const int DigitalOutPlmBit = 1 << 21;
    private const string CoaxOutputMode = "AUDIO_OUTPUT_COAX_MODE";

    internal static DigitalOutResolution? ParseDigitalOutResolution(string? reply)
    {
        string text = reply?.Trim() ?? string.Empty;
        if (text.StartsWith('{'))
        {
            try
            {
                if (JsonNode.Parse(text) is not JsonObject root) return null;
                return int.TryParse(root["sampleRate"]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rate) &&
                       int.TryParse(root["bitDepth"]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int bits) && rate > 0 && bits > 0
                    ? new DigitalOutResolution(rate, bits, root["cfgType"]?.ToString() == "1")
                    : null;
            }
            catch (System.Text.Json.JsonException) { return null; }
        }
        return text.Split(':') is [var r, var b, ..] && int.TryParse(r, NumberStyles.Integer, CultureInfo.InvariantCulture, out int plainRate) &&
               int.TryParse(b, NumberStyles.Integer, CultureInfo.InvariantCulture, out int plainBits) && plainRate > 0 && plainBits > 0
            ? new DigitalOutResolution(plainRate, plainBits, text.Split(':') is [_, _, "1", ..])
            : null;
    }

    internal static bool UsesJsonDigitalOut(string? statusEx) =>
        Version.TryParse(JsonField(statusEx, "audioOutputModeVer"), out var version) && version >= new Version(1, 3);

    internal static string DigitalOutQuery(string output, bool json) =>
        $"get{output}OutMaxCap" + (json ? ":" + new JsonObject { ["ver"] = DigitalOutJsonVersion }.ToJsonString() : string.Empty);

    internal static string DigitalOutCommand(string output, int rate, int bits, bool fixedResolution, bool json)
    {
        string type = fixedResolution ? "1" : "0";
        string value = json
            ? new JsonObject
            {
                ["ver"] = DigitalOutJsonVersion, ["sampleRate"] = rate.ToString(CultureInfo.InvariantCulture),
                ["bitDepth"] = bits.ToString(CultureInfo.InvariantCulture), ["cfgType"] = type
            }.ToJsonString()
            : $"{rate.ToString(CultureInfo.InvariantCulture)}:{bits.ToString(CultureInfo.InvariantCulture)}:{type}";
        return $"set{output}OutMaxCap:{value}";
    }

    private static bool IsWiimUltraProject(string project) =>
        project.StartsWith("WiiM_Ultra", StringComparison.Ordinal) || project is "220" or "257";

    private static bool HasNoDigitalOut(string project) =>
        IsAmpProject(project) || IsWiimBar(project) || IsSingleSpeaker(project) || project.Contains("AudioPro", StringComparison.OrdinalIgnoreCase);

    private static int HexOrNumber(string? value) =>
        value is null ? 0
        : value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? int.TryParse(value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hex) ? hex : 0
            : int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? number : 0;

    internal static bool HasOpticalOutResolution(string? statusEx)
    {
        string project = JsonField(statusEx, "project") ?? string.Empty;
        if (project.Length == 0 || HasNoDigitalOut(project)) return false;
        if (IsWiimUltraProject(project)) return true;
        bool hiFiSrc = Version.TryParse(JsonField(statusEx, "HiFiSRC_version"), out var src) && src >= new Version(1, 0);
        return hiFiSrc && (HexOrNumber(JsonField(statusEx, "capability")) & DigitalOutCapabilityBit) != 0 &&
               (HexOrNumber(JsonField(statusEx, "plm_support")) & DigitalOutPlmBit) != 0;
    }

    internal static bool HasCoaxOutResolution(string? statusEx, string? soundCards)
    {
        string project = JsonField(statusEx, "project") ?? string.Empty;
        if (project.Length == 0 || HasNoDigitalOut(project) || IsWiimMini(project)) return false;
        if (IsWiimUltraProject(project)) return true;
        var modes = ParseOutputModes(soundCards).Modes;
        return modes == null || modes.Contains(CoaxOutputMode);
    }

    internal async Task<(DigitalOutResolution? Optical, DigitalOutResolution? Coax, bool Json)> GetDigitalOutResolutionsAsync(string ip, string? statusEx,
        string? soundCards)
    {
        bool json = UsesJsonDigitalOut(statusEx);
        var optical = HasOpticalOutResolution(statusEx) ? SendToDeviceAsync(ip, DigitalOutQuery(OpticalOut, json)) : Task.FromResult<string?>(null);
        var coax = HasCoaxOutResolution(statusEx, soundCards) ? SendToDeviceAsync(ip, DigitalOutQuery(CoaxOut, json)) : Task.FromResult<string?>(null);
        await Task.WhenAll(optical, coax).ConfigureAwait(false);
        return (ParseDigitalOutResolution(optical.Result), ParseDigitalOutResolution(coax.Result), json);
    }

    internal async Task<bool> SetDigitalOutResolutionAsync(string ip, string output, int rate, int bits, bool fixedResolution, bool json)
    {
        if (!CommandSucceeded(await SendToDeviceAsync(ip, DigitalOutCommand(output, rate, bits, fixedResolution, json)).ConfigureAwait(false))) return false;
        return ParseDigitalOutResolution(await SendToDeviceAsync(ip, DigitalOutQuery(output, json)).ConfigureAwait(false)) is { } now &&
               now.Rate == rate && now.Fixed == fixedResolution;
    }
}
