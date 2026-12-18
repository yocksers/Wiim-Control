using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private readonly Dictionary<string, (Button Button, PathIcon Icon)> _powerButtons = new();

        private Button PowerButton(string ip, double iconSize, double buttonSize)
        {
            var (button, icon) = IconButton(Icons.Power);
            icon.Width = icon.Height = iconSize;
            button.Width = button.Height = buttonSize;
            button.Padding = new Thickness(0);
            button.MinHeight = 0;
            button.VerticalAlignment = VerticalAlignment.Center;
            button.IsEnabled = !_owner.IsDeviceLocked(ip);
            button.Click += async (_, _) => await PowerClickedAsync(ip, button);
            _powerButtons[ip] = (button, icon);
            ApplyPower(ip);
            return button;
        }

        private bool? PowerOf(string ip) => _statuses.TryGetValue(ip, out var status) ? status.PowerOn : null;

        private void ApplyPower(string ip)
        {
            if (!_powerButtons.TryGetValue(ip, out var power)) return;
            bool? on = PowerOf(ip);
            if (on == true) power.Icon.Foreground = Palette.AccentText;
            else power.Icon.ClearValue(PathIcon.ForegroundProperty);
            ToolTip.SetTip(power.Button, on switch
            {
                true => "On. Click to put it in standby.",
                false => "In standby. Click to switch it on.",
                _ => "Switch the device on or put it in standby"
            });
        }

        private async Task PowerClickedAsync(string ip, Button button)
        {
            if (PowerOf(ip) is { } on)
            {
                await SetDevicePowerAsync(ip, !on);
                return;
            }
            ShowDropdown(button,
            [
                DropdownAction("Switch on", () => SetDevicePowerAsync(ip, true)),
                DropdownAction("Standby", () => SetDevicePowerAsync(ip, false))
            ]);
        }

        private async Task SetDevicePowerAsync(string ip, bool on)
        {
            if (!await _owner.SetPowerAsync(ip, on))
            {
                await Dialogs.MessageAsync(this, on
                    ? $"{DeviceName(ip)} didn't wake up. Check that it's reachable."
                    : $"{DeviceName(ip)} didn't go to standby. Check that it's switched on and reachable.", _scale);
                return;
            }
            await Task.Delay(1500);
            await RefreshDeviceStatusesAsync();
        }

        private bool HasSourceButton(string ip) => _owner.IsOtherDevice(ip) && PcAudioSupported;

        private async Task<bool> ShowDenonInputMenuAsync(string ip, Button button)
        {
            if (!_owner.IsDenon(ip)) return false;
            button.IsEnabled = false;
            var inputs = await _owner.GetDenonInputsAsync(ip, refresh: true);
            button.IsEnabled = true;
            if (inputs == null)
            {
                await Dialogs.MessageAsync(this, "Couldn't get the inputs from the device. Check that it's switched on and reachable.", _scale);
                return true;
            }
            bool sending = PcAudioSupported && _owner.IsPlayingPcAudio(ip);
            string current = sending ? string.Empty : _statuses.TryGetValue(ip, out var status) ? status.InputLabel : string.Empty;
            var choices = inputs.Select(input => new DropdownChoice(input.Label, input.Label == current, true, async () =>
            {
                if (!await _owner.SwitchDenonInputAsync(ip, input))
                {
                    await Dialogs.MessageAsync(this, "The device didn't switch the input. Check that it's switched on and reachable.", _scale);
                    return;
                }
                if (sending) await _owner.SetPcAudioAsync(ip, false);
                if (_inputLabels.TryGetValue(ip, out var label)) label.Text = input.Label;
                await Task.Delay(1500);
                await RefreshDeviceStatusesAsync();
            })).ToList();
            if (PcAudioSupported)
                choices.Add(DropdownAction(sending ? "Stop streaming from computer" : "Stream from computer", () => SetPcAudioAsync(ip, !sending)));
            ShowDropdown(button, choices);
            return true;
        }
    }
}
