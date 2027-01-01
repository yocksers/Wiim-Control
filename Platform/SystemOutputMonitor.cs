using System.Diagnostics;

namespace WiimControl;

sealed class SystemOutputMonitor : IOutputDeviceMonitor
{
    internal sealed record Reading(List<(string Id, string Name)> Outputs, string? DefaultId);

    private static readonly TimeSpan MacInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan EventSettle = TimeSpan.FromMilliseconds(250);

    private readonly object _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Func<Reading> _read;
    private readonly Timer _settle;
    private Process? _events;
    private HashSet<string> _disabled;
    private volatile Reading _last = new([], null);
    private volatile bool _outputActive = true;

    public bool IsEnabledOutputActive => _outputActive;
    public List<(string Id, string Name)> Outputs => _last.Outputs;

    public event Action<bool>? StatusChanged;
    public event Action? DefaultDeviceChanged;

    public SystemOutputMonitor(IEnumerable<string> disabledDeviceIds, Func<Reading>? read = null, bool watch = true)
    {
        _disabled = new HashSet<string>(disabledDeviceIds, StringComparer.OrdinalIgnoreCase);
        _read = read ?? (() => new Reading(ComputerOutputs.List(), ComputerOutputs.DefaultId()));
        _settle = new Timer(_ => Check());
        if (watch) _ = Task.Run(WatchAsync);
    }

    public bool IsCurrentDeviceEnabled() => DefaultOutputIsAllowed(_disabled);

    public bool DefaultOutputIsAllowed(IReadOnlySet<string> disabledDeviceIds) =>
        _last.DefaultId is not { Length: > 0 } id || !disabledDeviceIds.Contains(id);

    public void SetDisabledDevices(IEnumerable<string> deviceIds)
    {
        _disabled = new HashSet<string>(deviceIds, StringComparer.OrdinalIgnoreCase);
        UpdateStatus();
    }

    internal void Check()
    {
        bool changed;
        lock (_gate)
        {
            if (_stop.IsCancellationRequested) return;
            string? before = _last.DefaultId;
            try { _last = _read(); }
            catch (Exception ex)
            {
                ErrorLog.Unexpected("Sound outputs", ex);
                return;
            }
            changed = !string.Equals(before, _last.DefaultId, StringComparison.OrdinalIgnoreCase);
        }
        if (changed) DefaultDeviceChanged?.Invoke();
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        bool active = IsCurrentDeviceEnabled();
        if (active == _outputActive) return;
        _outputActive = active;
        StatusChanged?.Invoke(active);
    }

    private async Task WatchAsync()
    {
        try
        {
            while (true)
            {
                Check();
                if (OperatingSystem.IsLinux())
                {
                    await FollowPulseEventsAsync().ConfigureAwait(false);
                    await Task.Delay(ReconnectDelay, _stop.Token).ConfigureAwait(false);
                }
                else await Task.Delay(MacInterval, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }

    internal static bool IsOutputEvent(string line) =>
        line.Contains(" on server", StringComparison.Ordinal) ||
        line.Contains(" on sink #", StringComparison.Ordinal) && !line.Contains("'change'", StringComparison.Ordinal);

    private async Task FollowPulseEventsAsync()
    {
        var start = new ProcessStartInfo("pactl")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true
        };
        start.ArgumentList.Add("subscribe");
        start.Environment["LC_ALL"] = "C";
        try
        {
            using var process = Process.Start(start);
            if (process == null) return;
            lock (_gate) _events = process;
            try
            {
                if (_stop.IsCancellationRequested) return;
                _ = process.StandardError.ReadToEndAsync();
                _settle.Change(EventSettle, Timeout.InfiniteTimeSpan);
                while (await process.StandardOutput.ReadLineAsync(_stop.Token).ConfigureAwait(false) is { } line)
                    if (IsOutputEvent(line)) _settle.Change(EventSettle, Timeout.InfiniteTimeSpan);
            }
            finally
            {
                lock (_gate) _events = null;
                Stop(process);
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { }
    }

    private static void Stop(Process process)
    {
        try { process.Kill(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _settle.Dispose();
        lock (_gate)
            if (_events is { } events) Stop(events);
    }
}
