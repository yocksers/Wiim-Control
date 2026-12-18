using System.Text.Json.Nodes;

namespace WiimControl;

sealed record SoundModeSettings(
    string? SoundMode, List<string> SoundModes,
    string? DolbyMode, List<string> DolbyModes,
    string? VoiceLevel, List<string> VoiceLevels)
{
    public bool IsEmpty => SoundModes.Count == 0 && DolbyModes.Count == 0 && VoiceLevels.Count == 0;
}

sealed partial class WiimController
{
    internal async Task<SoundModeSettings?> GetSoundModesAsync(string ip)
    {
        var capability = SendToDeviceAsync(ip, "GetAcousticCapability");
        var soundMode = SendToDeviceAsync(ip, "EQGetSoundMode:{}");
        var dolby = SendToDeviceAsync(ip, "get_soundeffect:dap");
        var voiceLevel = SendToDeviceAsync(ip, "EQGetVoiceLevel:{}");
        await Task.WhenAll(capability, soundMode, dolby, voiceLevel).ConfigureAwait(false);
        if (capability.Result == null && soundMode.Result == null && dolby.Result == null && voiceLevel.Result == null) return null;
        var modes = ParseSoundModes(soundMode.Result);
        var effects = ParseSoundEffects(dolby.Result);
        var levels = ParseVoiceLevel(voiceLevel.Result, capability.Result);
        return new SoundModeSettings(modes.Current, modes.Modes, effects.Current, effects.Effects, levels.Current, levels.Levels);
    }

    internal Task<bool> SetSoundModeAsync(string ip, string mode) =>
        SendSettingAsync(ip, "EQSetSoundMode:" + new JsonObject { ["UserMode"] = mode }.ToJsonString());

    internal Task<bool> SetDolbyModeAsync(string ip, string mode) =>
        SendSettingAsync(ip, "set_soundeffect:dap:" + mode.ToLowerInvariant());

    internal Task<bool> SetVoiceLevelAsync(string ip, string level) =>
        SendSettingAsync(ip, "EQSetVoiceLevel:" + new JsonObject { ["Level"] = level }.ToJsonString());
}
