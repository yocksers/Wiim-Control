namespace WiimControl;

sealed record ComputerLink(bool Wired, HashSet<string> DisabledOutputs);

sealed partial class WiimController
{
    private readonly Dictionary<string, ComputerLink> _computerLinks = new(StringComparer.OrdinalIgnoreCase);

    private ComputerLink ComputerLinkOf(string ip) =>
        _computerLinks.GetValueOrDefault(LockKeyOf(ip)) ?? _computerLinks.GetValueOrDefault(ip) ?? new ComputerLink(_computerWired, _disabledOutputIds);

    internal bool IsComputerWired(string ip) => ComputerLinkOf(ip).Wired;

    internal IReadOnlySet<string> DisabledOutputsOf(string ip) => ComputerLinkOf(ip).DisabledOutputs;

    internal bool IsOutputEnabled(string ip, string id) => !DisabledOutputsOf(ip).Contains(id);

    internal void SetComputerWired(string ip, bool wired) => SetComputerLink(ip, wired, DisabledOutputsOf(ip));

    internal void SetOutputEnabled(string ip, string id, bool enabled) =>
        SetComputerLink(ip, IsComputerWired(ip), enabled ? DisabledOutputsOf(ip).Where(d => !SameOutput(d, id)) : DisabledOutputsOf(ip).Append(id));

    internal void AllowAllOutputs(string ip) => SetComputerLink(ip, IsComputerWired(ip), []);

    private static bool SameOutput(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    internal void SetComputerLink(string ip, bool wired, IEnumerable<string> disabledOutputs)
    {
        if (ip.Length == 0) return;
        var link = new ComputerLink(wired, new HashSet<string>(disabledOutputs, StringComparer.OrdinalIgnoreCase));
        _computerLinks.Remove(ip);
        _computerLinks[LockKeyOf(ip)] = link;
        OnComputerLinksChanged();
    }

    internal void UseSetupComputerLink(string ip, bool wired, IEnumerable<string> disabledOutputs)
    {
        bool noDevice = ip.Length == 0;
        _computerWired = noDevice && wired;
        _disabledOutputIds = noDevice ? new HashSet<string>(disabledOutputs, StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _computerLinks.Clear();
        SetComputerLink(ip, wired, disabledOutputs);
    }

    private void OnComputerLinksChanged()
    {
        UseOutputsOfActiveDevice();
        SaveConfig();
        UpdateTrayStatus();
        UpdateVolumeKeyRegistration();
        OnComputerOutputChanged();
    }

    private void UseOutputsOfActiveDevice()
    {
        _outputMonitor?.SetDisabledDevices(DisabledOutputsOf(_deviceIp));
        BuildOutputDevicesMenu();
    }

    private bool OutputReaches(string ip) => _outputMonitor?.DefaultOutputIsAllowed(DisabledOutputsOf(ip)) ?? true;

    private string SerializeComputerLinks() => string.Join('\u0002', _computerLinks.Select(entry =>
        string.Join('\u0001', entry.Key, entry.Value.Wired, string.Join('|', entry.Value.DisabledOutputs))));

    private void ParseComputerLinks(string value)
    {
        _computerLinks.Clear();
        foreach (string entry in value.Split('\u0002', StringSplitOptions.RemoveEmptyEntries))
            if (entry.Split('\u0001') is [{ Length: > 0 } key, var wired, var disabled])
                _computerLinks[key] = new ComputerLink(!IsWord(wired, "false"), IdSet(disabled));
    }
}
