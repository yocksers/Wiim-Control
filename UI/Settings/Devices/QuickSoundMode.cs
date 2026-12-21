namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private bool QuickSoundModes(string? ip) =>
            ip != null && IsWiimBar(_owner._deviceProjects.GetValueOrDefault(ip)) && _statuses.TryGetValue(ip, out var status) &&
            InputOfMode(status.Mode) is "HDMI" or "optical";

        private static string DolbyModeName(string mode) =>
            AudioSettingsPage.DolbyModeTexts.TryGetValue(mode, out var text) ? text.Name : AudioSettingsPage.ModeName(mode);

        private async Task<List<DropdownChoice>> SoundModeChoicesAsync(string ip, bool locked)
        {
            if (!QuickSoundModes(ip) || await _owner.GetSoundModesAsync(ip) is not { DolbyModes.Count: > 0 } modes) return [];
            var choices = new List<DropdownChoice> { DropdownHeading("Sound mode") };
            foreach (var mode in modes.DolbyModes)
            {
                string chosen = mode;
                choices.Add(new DropdownChoice(DolbyModeName(mode), string.Equals(mode, modes.DolbyMode, StringComparison.OrdinalIgnoreCase), !locked,
                    async () =>
                    {
                        if (!await _owner.SetDolbyModeAsync(ip, chosen))
                            await Dialogs.MessageAsync(this, "The device didn't accept the change.", _scale);
                    }));
            }
            return choices;
        }
    }
}
