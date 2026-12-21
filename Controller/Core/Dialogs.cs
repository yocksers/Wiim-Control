namespace WiimControl;

sealed partial class WiimController
{
    private Task<List<KnownDevice>?> PickOrEnterDevicesAsync(List<KnownDevice> devices) => Dialogs.PickDevicesAsync(devices, UiScale);
}
