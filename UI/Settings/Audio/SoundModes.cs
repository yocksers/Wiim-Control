using Avalonia.Controls;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class AudioSettingsPage
        {
            private readonly Panel _soundModesHost = new();

            internal static readonly Dictionary<string, (string Name, string Description)> DolbyModeTexts = new(StringComparer.OrdinalIgnoreCase)
            {
                ["off"] = ("Off", "Keep the original sound without applying Dolby audio processing."),
                ["movie"] = ("Movie", "Delivers immersive sound and enhanced clarity for movies."),
                ["music"] = ("Music", "Provides rich, detailed sound with more depth and balance."),
                ["night"] = ("Night", "Keeps voices clear and reduces loud sounds for comfortable night listening."),
                ["voice"] = ("Voice", "Enhances dialogue and voice clarity for speech-based content.")
            };

            private static readonly Dictionary<string, (string Name, string Description)> SoundModeTexts = new(StringComparer.OrdinalIgnoreCase)
            {
                ["auto"] = ("Auto", "Automatically switches to Movie mode for HDMI and Music mode for other inputs."),
                ["music"] = ("Music", "Low-latency processing for tight, accurate bass. Best for Hi-Fi listening."),
                ["movie"] = ("Movie", "Enhanced depth and impact for cinematic experience. Best for action movies.")
            };

            private static readonly Dictionary<string, (string Name, string Description)> NoModeTexts = [];

            internal static string ModeName(string value)
            {
                string text = value.Replace('_', ' ').Trim();
                return text.Length == 0 ? value : char.ToUpperInvariant(text[0]) + text[1..].ToLowerInvariant();
            }

            private void ShowSoundModes(string ip, SoundModeSettings? modes)
            {
                _soundModesHost.Children.Clear();
                if (modes == null || modes.IsEmpty) return;
                var rows = new List<Control>();
                if (modes.DolbyModes.Count > 0)
                {
                    rows.AddRange(ModeChoice("Dolby sound mode", modes.DolbyModes, modes.DolbyMode, DolbyModeTexts,
                        mode => window._owner.SetDolbyModeAsync(ip, mode)));
                    rows.Add(Muted("Dolby sound modes are used for HDMI and optical input."));
                }
                if (modes.SoundModes.Count > 0)
                    rows.AddRange(ModeChoice("Sound mode", modes.SoundModes, modes.SoundMode, SoundModeTexts,
                        mode => window._owner.SetSoundModeAsync(ip, mode)));
                if (modes.VoiceLevels.Count > 0)
                {
                    var choice = ModeChoice("Voice level", modes.VoiceLevels, modes.VoiceLevel, NoModeTexts, level => window._owner.SetVoiceLevelAsync(ip, level));
                    ToolTip.SetTip(choice[0], "How much speech and dialogue are lifted above the rest of the sound");
                    rows.Add(choice[0]);
                }
                _soundModesHost.Children.Add(Card("Sound modes", rows.ToArray()));
            }

            private List<Control> ModeChoice(string text, List<string> values, string? current,
                IReadOnlyDictionary<string, (string Name, string Description)> texts, Func<string, Task<bool>> apply)
            {
                string Name(string value) => texts.TryGetValue(value, out var t) ? t.Name : ModeName(value);
                string Description(string? value) => value != null && texts.TryGetValue(value, out var t) ? t.Description : string.Empty;
                var combo = new ComboBox { Width = FieldWidth };
                int index = current != null ? values.FindIndex(v => v.Equals(current, StringComparison.OrdinalIgnoreCase)) : -1;
                if (index < 0) combo.Items.Add(ComboItem(-1, "Unknown"));
                for (int i = 0; i < values.Count; i++) combo.Items.Add(ComboItem(i, Name(values[i])));
                combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().First(item => item.Tag is int v && v == index);
                var description = Muted(Description(current));
                description.IsVisible = description.Text is { Length: > 0 };
                combo.SelectionChanged += async (_, _) =>
                {
                    if ((combo.SelectedItem as ComboBoxItem)?.Tag is not int selected || selected < 0 || selected == index) return;
                    description.Text = Description(values[selected]);
                    description.IsVisible = description.Text is { Length: > 0 };
                    await ChangeAmpVolumeAsync(() => apply(values[selected]));
                };
                return [LabeledRow(text, combo), description];
            }
        }
    }
}
