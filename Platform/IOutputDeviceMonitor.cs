namespace WiimControl;

interface IOutputDeviceMonitor : IDisposable
{
    bool IsEnabledOutputActive { get; }
    bool IsCurrentDeviceEnabled();
    bool DefaultOutputIsAllowed(IReadOnlySet<string> disabledDeviceIds);
    void SetDisabledDevices(IEnumerable<string> deviceIds);
    event Action<bool>? StatusChanged;
    event Action? DefaultDeviceChanged;
}
