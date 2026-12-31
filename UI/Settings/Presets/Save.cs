using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed record PresetSlot(string Ip, int Number, PresetInfo? Current);

        private async Task<PresetSlot?> PickPresetSlotAsync(string what, string? preferredIp, string? note)
        {
            var devices = _owner._knownDevices.ToList();
            if (devices.Count == 0)
            {
                await Dialogs.MessageAsync(this, "Add a WiiM device on the Devices page first.", _scale);
                return null;
            }
            var device = new SteadyComboBox { Width = 380, Margin = new Thickness(0, 12, 0, 0) };
            foreach (var d in devices) device.Items.Add(ComboItem(d.Ip, d.Name));
            string start = devices.Any(d => d.Ip == preferredIp) ? preferredIp! : devices.Any(d => d.Ip == _owner._deviceIp) ? _owner._deviceIp : devices[0].Ip;
            device.SelectedIndex = devices.FindIndex(d => d.Ip == start);
            var slots = new ListBox { Width = 380, Height = 280, Margin = new Thickness(0, 10, 0, 0), Background = Palette.Input, ItemsPanel = ScaledContent.PlainItems };
            var loading = new TextBlock { Classes = { "muted", "small" }, Margin = new Thickness(0, 8, 0, 0) };
            var content = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = $"Save {what} as a preset", Classes = { "heading" }, TextWrapping = TextWrapping.Wrap, MaxWidth = 380 },
                    device, loading, slots
                }
            };
            if (note != null)
                content.Children.Add(new TextBlock { Text = note, Classes = { "muted", "small" }, TextWrapping = TextWrapping.Wrap, MaxWidth = 380, Margin = new Thickness(0, 10, 0, 0) });

            var shown = new List<PresetSlot>();
            int version = 0;
            async Task LoadAsync()
            {
                int mine = ++version;
                if (AmpOf(device) is not { } ip) return;
                slots.Items.Clear();
                shown.Clear();
                loading.Text = "Loading presets…";
                var presets = await _owner.GetPresetsAsync(ip);
                if (mine != version) return;
                if (presets == null)
                {
                    loading.Text = "Couldn't reach this device.";
                    return;
                }
                loading.Text = "Choose a preset number:";
                for (int number = 1; number <= presets.Slots; number++)
                {
                    var current = presets.Presets.FirstOrDefault(p => p.Number == number);
                    shown.Add(new PresetSlot(ip, number, current));
                    string label = current == null ? Loc.T("Empty")
                        : current.IsRoutine ? Loc.F("Routine: {0}", current.Name)
                        : current.Source.Length > 0 ? $"{current.Name}  ·  {Loc.T(SourceLabel(current.Source))}" : current.Name;
                    var text = new ContentText { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320 };
                    if (current == null) text.Classes.Add("muted");
                    slots.Items.Add(new ListBoxItem
                    {
                        Content = new StackPanel
                        {
                            Orientation = Orientation.Horizontal, Spacing = 10,
                            Children = { new TextBlock { Text = $"{number}", MinWidth = 22, Classes = { "muted" } }, text }
                        }
                    });
                }
                slots.SelectedIndex = Math.Max(0, shown.FindIndex(s => s.Current == null));
            }
            device.SelectionChanged += async (_, _) => await LoadAsync();
            _ = LoadAsync();
            if (!await Dialogs.ChooseAsync(this, content, "Save", _scale) || slots.SelectedIndex < 0 || slots.SelectedIndex >= shown.Count) return null;
            var slot = shown[slots.SelectedIndex];
            if (slot.Current is { } existing)
            {
                string question = existing.IsRoutine
                    ? $"Preset {slot.Number} runs the routine {existing.Name}. Replace it with {what}?"
                    : $"Replace preset {slot.Number} ({existing.Name}) with {what}?";
                if (!await Dialogs.ConfirmAsync(this, question, _scale)) return null;
            }
            return slot;
        }

        private async Task FinishPresetSaveAsync(PresetSlot slot, string what, string? problem, TextBlock status)
        {
            if (problem != null)
            {
                status.Text = string.Empty;
                await Dialogs.MessageAsync(this, problem, _scale);
                return;
            }
            status.Text = $"Saved {what} as preset {slot.Number} on {DeviceName(slot.Ip)}";
            OnPresetsChanged(slot.Ip);
        }
    }
}
