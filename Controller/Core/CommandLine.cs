using System.Globalization;
using System.Text;

namespace WiimControl;

sealed partial class WiimController
{
    private static string CommandKey(string text) => new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    internal string? FindDeviceByName(string name)
    {
        string wanted = name.Trim();
        var devices = AllDevices;
        if (devices.Any(d => d.Ip == wanted)) return wanted;
        var exact = devices.Where(d => d.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count > 0) return exact[0].Ip;
        string key = CommandKey(wanted);
        var loose = devices.Where(d => CommandKey(d.Name) == key).ToList();
        if (loose.Count > 0) return loose[0].Ip;
        var starts = devices.Where(d => key.Length > 0 && CommandKey(d.Name).StartsWith(key, StringComparison.Ordinal)).ToList();
        return starts.Count == 1 ? starts[0].Ip : null;
    }

    internal async Task<string?> HandleCommandLineAsync(string line)
    {
        string ip = _deviceIp;
        var problems = new List<string>();
        string? reply = null;
        foreach (string part in line.Split(CommandChannel.Separator, StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = part.IndexOf('=');
            string name = equals < 0 ? part : part[..equals];
            string value = equals < 0 ? string.Empty : part[(equals + 1)..];
            string? problem = null;
            switch (name)
            {
                case "device":
                    if (FindDeviceByName(value) is { } found) ip = found;
                    else
                    {
                        Notify($"There's no device called \"{value}\".");
                        return $"error=There's no device called \"{value}\".{Environment.NewLine}";
                    }
                    break;
                case "volume":
                    problem = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int volume) && volume is >= 0 and <= 100
                        ? await SetVolumeAsync(ip, volume) ? null : $"{DeviceNameOf(ip)} didn't change its volume."
                        : "The volume has to be a number from 0 to 100.";
                    break;
                case "preset":
                    problem = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int preset) && preset is >= 1 and <= 99
                        ? await PlayPresetOnAsync(ip, preset) ? null : $"{DeviceNameOf(ip)} didn't play preset {preset}."
                        : "The preset has to be a number, for example 3.";
                    break;
                case "input":
                    problem = await SwitchInputByNameAsync(ip, value);
                    break;
                case "sleep":
                    problem = value.Equals("off", StringComparison.OrdinalIgnoreCase) || value == "0"
                        ? await SetSleepTimerAsync(ip, 0) ? null : $"{DeviceNameOf(ip)} didn't turn its sleep timer off."
                        : int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes) && minutes is > 0 and <= 1440
                            ? await SetSleepTimerAsync(ip, minutes) ? null : $"{DeviceNameOf(ip)} didn't start its sleep timer."
                            : "The sleep timer needs a number of minutes, or off.";
                    break;
                case "eq":
                    problem = await LoadEqByNameAsync(ip, value);
                    break;
                case "standby":
                    problem = ReplyIsOk(await SendToDeviceAsync(ip, "setShutdown:0")) ? null : $"{DeviceNameOf(ip)} didn't go to standby.";
                    break;
                case "wake":
                    problem = await WakeDeviceAsync(ip);
                    break;
                case "mini-player":
                    ShowMiniPlayer(ip);
                    break;
                case "big-player":
                    ShowSettingsWindow();
                    _settingsWindow?.OpenBigPlayer(ip);
                    break;
                case "dynamic-eq":
                    ToggleDynamicEq(ip);
                    break;
                case CommandChannel.StatusCommand:
                    reply = await StatusTextAsync(ip);
                    break;
                case "show":
                    ShowSettingsWindow();
                    break;
                default:
                    problem = await RunCommandOnAsync(ip, name);
                    break;
            }
            if (problem != null) problems.Add(problem);
        }
        if (problems.Count == 0) return reply;
        Notify(problems[0]);
        return (reply ?? string.Empty) + string.Join(string.Empty, problems.Select(p => $"error={p}{Environment.NewLine}"));
    }

    private async Task<string?> RunCommandOnAsync(string ip, string command)
    {
        if (ip == _deviceIp)
        {
            if (command is "vol++" or "vol--" or "mute" or "playpause" or "next" or "prev" or "stop")
            {
                RunPlayerCommand(command);
                return null;
            }
            return $"Unknown command: {command}";
        }
        switch (command)
        {
            case "vol++" or "vol--":
                if (await GetVolumeAsync(ip) is not { } current) return $"{DeviceNameOf(ip)} didn't answer.";
                return await SetVolumeAsync(ip, ApplyVolumeStep(current.Volume, command == "vol++" ? 1 : -1)) ? null : $"{DeviceNameOf(ip)} didn't change its volume.";
            case "mute":
                if (await GetVolumeAsync(ip) is not { } level) return $"{DeviceNameOf(ip)} didn't answer.";
                return await SetMuteAsync(ip, !level.Muted) ? null : $"{DeviceNameOf(ip)} didn't change mute.";
            case "playpause" or "next" or "prev" or "stop":
                return await SendTransportAsync(ip, command == "playpause" ? "onepause" : command) ? null : $"{DeviceNameOf(ip)} didn't answer.";
            default:
                return $"Unknown command: {command}";
        }
    }

    private async Task<string?> SwitchInputByNameAsync(string ip, string wanted)
    {
        string key = CommandKey(wanted);
        var all = await GetAllInputsAsync(ip) ?? [];
        var inputs = all.Select(i => i.Mode).ToList();
        string? match = inputs.FirstOrDefault(i => CommandKey(i) == key || CommandKey(InputLabel(i)) == key || CommandKey(InputName(ip, i)) == key)
                        ?? inputs.FirstOrDefault(i => key.Length > 0 && (CommandKey(InputLabel(i)).StartsWith(key, StringComparison.Ordinal) ||
                                                                          CommandKey(InputName(ip, i)).StartsWith(key, StringComparison.Ordinal)));
        if (match == null)
            return inputs.Count > 0
                ? $"{DeviceNameOf(ip)} has no input called \"{wanted}\". It has: {string.Join(", ", inputs.Select(i => InputName(ip, i)))}."
                : $"{DeviceNameOf(ip)} didn't list its inputs.";
        if (all.FirstOrDefault(i => i.Mode == match) is { Shown: false })
            return $"{InputName(ip, match)} is turned off in {DeviceNameOf(ip)}'s input settings. Turn it on on the Inputs page first.";
        return await SwitchInputAsync(ip, match) ? null : $"{DeviceNameOf(ip)} didn't switch to {InputName(ip, match)}.";
    }

    private async Task<string?> LoadEqByNameAsync(string ip, string wanted)
    {
        var eq = await GetEqStateAsync(ip);
        string source = eq?.Source ?? string.Empty;
        if (wanted.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            bool off = source.Length > 0 ? await TurnEqOffAsync(ip, source, eq?.PluginUri ?? DefaultEqPlugin) : await SetEqEnabledAsync(ip, false);
            return off ? null : $"{DeviceNameOf(ip)} didn't turn its EQ off.";
        }
        foreach (string plugin in new[] { PeqPlugin, DefaultEqPlugin })
        {
            var list = await GetEqPresetListAsync(ip, plugin);
            if (list.Custom.Concat(list.BuiltIn).FirstOrDefault(n => n.Equals(wanted, StringComparison.OrdinalIgnoreCase)) is not { } name) continue;
            bool loaded = source.Length > 0
                ? await SetEqTypeAsync(ip, source, plugin) && await LoadSourcePresetAsync(ip, source, plugin, name)
                : await LoadEqPresetAsync(ip, name) && await SetEqEnabledAsync(ip, true);
            if (loaded) EqualizerChangedBehindPage(ip);
            return loaded ? null : $"{DeviceNameOf(ip)} didn't load the EQ preset \"{name}\".";
        }
        return $"{DeviceNameOf(ip)} has no EQ or PEQ preset called \"{wanted}\".";
    }

    private async Task<string?> WakeDeviceAsync(string ip)
    {
        if (await GetDeviceStatusAsync(ip) is not { } status) return $"{DeviceNameOf(ip)} didn't answer.";
        string input = InputOfMode(status.Mode) ?? "wifi";
        return await SwitchInputAsync(ip, input) ? null : $"{DeviceNameOf(ip)} didn't wake up.";
    }

    private async Task<string> StatusTextAsync(string ip)
    {
        var status = await GetDeviceStatusAsync(ip);
        var text = new StringBuilder();
        void Line(string key, string value) => text.Append(key).Append('=').Append(value.Replace('\n', ' ').Replace('\r', ' ')).Append(Environment.NewLine);
        Line("device", DeviceNameOf(ip));
        Line("ip", ip);
        if (status == null)
        {
            Line("error", $"{DeviceNameOf(ip)} didn't answer.");
            return text.ToString();
        }
        Line("state", status.PlayState);
        Line("volume", status.Volume.Volume.ToString(CultureInfo.InvariantCulture));
        Line("muted", status.Volume.Muted ? "yes" : "no");
        Line("input", InputName(ip, InputOfMode(status.Mode) ?? "wifi"));
        Line("title", status.Title);
        Line("artist", status.Artist);
        Line("album", status.Album);
        Line("dynamic-eq", LoudnessFor(ip).On ? "on" : "off");
        Line("sleep-timer", status.SleepSeconds > 0 ? $"{(status.SleepSeconds + 59) / 60} min" : "off");
        return text.ToString();
    }
}
