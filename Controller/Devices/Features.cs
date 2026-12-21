using System.Text.Json.Nodes;

namespace WiimControl;

sealed partial class WiimController
{
    internal const string FeatureFixedVolume = "FEATURE_FIXED_VOLUME";
    internal const string FeatureLineOutLevel = "FEATURE_LINE_OUT_LEVEL";
    internal const string FeatureVolumeLimit = "FEATURE_VOLUME_LIMIT";
    internal const string FeatureAudioChannel = "FEATURE_AUDIO_CHANNEL";
    internal const string FeatureVolumeBalance = "FEATURE_VOLUME_BALANCE";
    internal const string FeatureFadeEffects = "FEATURE_FADE_EFFECTS";
    internal const string FeatureStatusLight = "FEATURE_STATUS_LIGHT";
    internal const string FeatureTouchControls = "FEATURE_TOUCH_CONTROLS";
    internal const string FeatureVolumeIndicator = "FEATURE_VOLUME_INDICATOR";
    internal const string FeatureButtonVolumeStep = "FEATURE_BUTTON_VOLUME_STEP";
    internal const string FeatureCecVolumeStep = "FEATURE_CEC_VOLUME_STEP";
    private static readonly TimeSpan FeatureCacheTime = TimeSpan.FromMinutes(5);
    private static readonly Version FeatureListVersion = new(1, 0);
    private readonly Dictionary<string, (DateTime Time, HashSet<string>? Features)> _features = [];

    internal static bool UsesFeatureList(string? statusEx) =>
        Version.TryParse(JsonField(statusEx, "deviceSettingVer"), out var version) && version >= FeatureListVersion;

    internal static HashSet<string>? ParseFeatures(string? json)
    {
        try
        {
            if (JsonNode.Parse(json ?? string.Empty) is not JsonObject root || root["feature"] is not JsonArray list) return null;
            return list.OfType<JsonObject>().Select(f => f["name"]?.GetValue<string>()).OfType<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception) { return null; }
    }

    internal static bool Allows(HashSet<string>? features, string feature) => features == null || features.Contains(feature);

    internal async Task<HashSet<string>?> GetDeviceFeaturesAsync(string ip, string? statusEx = null)
    {
        lock (_features)
            if (_features.TryGetValue(ip, out var cached) && DateTime.UtcNow - cached.Time < FeatureCacheTime) return cached.Features;
        statusEx ??= await SendToDeviceAsync(ip, "getStatusEx").ConfigureAwait(false);
        if (statusEx == null) return null;
        var features = UsesFeatureList(statusEx) ? ParseFeatures(await SendToDeviceAsync(ip, "getFeatureCapbility").ConfigureAwait(false)) : null;
        lock (_features) _features[ip] = (DateTime.UtcNow, features);
        return features;
    }
}
