namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private async Task<bool> RefuseLockedAsync(params string?[] ips)
        {
            if (ips.FirstOrDefault(ip => !string.IsNullOrEmpty(ip) && _owner.IsDeviceLocked(ip!)) is not { } locked) return false;
            await Dialogs.MessageAsync(this, $"{DeviceName(locked)} is locked. Unlock it on the Devices page to play or change music on it.", _scale);
            return true;
        }
    }
}
