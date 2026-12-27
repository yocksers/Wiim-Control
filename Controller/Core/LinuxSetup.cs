using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private static readonly TimeSpan TrayHostRetry = TimeSpan.FromSeconds(3);
    private const int TrayHostTries = 5;
    private string _linuxChecksDismissed = string.Empty;

    private HashSet<string> DismissedLinuxChecks =>
        [.. _linuxChecksDismissed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    private async Task CheckLinuxSetupAsync()
    {
        bool? tray = await LinuxChecks.HasTrayHostAsync().ConfigureAwait(false);
        for (int i = 0; tray == false && i < TrayHostTries; i++)
        {
            await Task.Delay(TrayHostRetry).ConfigureAwait(false);
            tray = await LinuxChecks.HasTrayHostAsync().ConfigureAwait(false);
        }
        var problems = LinuxChecks.Problems(tray, LinuxSession.IsGnome(Environment.GetEnvironmentVariable), PulseMonitorCapture.Available,
            LinuxChecks.HasSoundServer(Environment.GetEnvironmentVariable), LinuxChecks.Family());
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            if (tray == false && _settingsWindow is not { IsVisible: true }) ShowSettingsWindow();
            var dismissed = DismissedLinuxChecks;
            var shown = problems.Where(p => !dismissed.Contains(p.Key)).ToList();
            if (shown.Count == 0) return;
            if (!await Dialogs.LinuxSetupAsync(_settingsWindow is { IsVisible: true } window ? window : null, shown, UiScale)) return;
            dismissed.UnionWith(shown.Select(p => p.Key));
            _linuxChecksDismissed = string.Join(',', dismissed.Order(StringComparer.Ordinal));
            SaveConfig();
        });
    }
}
