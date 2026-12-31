using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private bool _setupDone = true;
    private bool _computerWired = true;
    private SettingsWindow.SetupWizard? _setupWizard;

    internal bool ComputerWired
    {
        get => _computerWired;
        set
        {
            if (_computerWired == value) return;
            _computerWired = value;
            SaveConfig();
            OnComputerOutputChanged();
        }
    }

    internal static bool NeedsSetup(bool configFound, bool setupDone, string deviceIp) => configFound ? !setupDone : string.IsNullOrWhiteSpace(deviceIp);

    internal void UseSetupDevices(KnownDevice main, IEnumerable<KnownDevice> devices)
    {
        foreach (var device in devices)
            if (!AllDevices.Any(k => k.Ip == device.Ip || SameDeviceId(k.Uuid, device.Uuid))) _knownDevices.Add(device);
        var known = AllDevices.FirstOrDefault(k => k.Ip == main.Ip || SameDeviceId(k.Uuid, main.Uuid));
        if (known.Ip == _deviceIp)
        {
            RefreshDeviceStatusUi();
            SaveConfig();
        }
        else SwitchDevice(known);
        _ = FillMissingDeviceIdsAsync();
    }

    private async Task RunFirstSetupAsync()
    {
        var closed = new TaskCompletionSource();
        var wizard = new SettingsWindow.SetupWizard(this, firstRun: true);
        wizard.Closed += (_, _) => closed.TrySetResult();
        _setupWizard = wizard;
        wizard.Show();
        wizard.Activate();
        MacWindows.BringToFront(wizard);
        await closed.Task;
        _setupWizard = null;
        if (!wizard.Finished) return;
        _setupDone = true;
        SaveConfig();
        ShowSettingsWindow();
    }

    internal async Task RunSetupAgainAsync()
    {
        if (_settingsWindow is not { } window) return;
        var wizard = new SettingsWindow.SetupWizard(this, firstRun: false);
        await wizard.ShowDialog(window);
        if (wizard.Finished) ReopenSettingsWindow();
    }

    private void ReopenSettingsWindow()
    {
        if (_settingsWindow is not { } window) return;
        var position = window.Position;
        bool normal = window.WindowState == Avalonia.Controls.WindowState.Normal;
        window.Closed += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            ShowSettingsWindow();
            if (normal && _settingsWindow != null) _settingsWindow.Position = position;
        });
        window.Close();
    }
}
