using Avalonia.Controls;

namespace WiimControl;

sealed partial class WiimController
{
    internal static string OtherSpeakerSide(string picked, string other, Func<string, bool> playsBoth) =>
        picked.Length > 0 && playsBoth(picked) ? picked : other.Length > 0 && playsBoth(other) ? string.Empty : other;

    internal static (string Left, string Right) CompleteSpeakerSides(string left, string right, Func<string, bool> playsBoth) =>
        right.Length == 0 && left.Length > 0 && playsBoth(left) ? (left, left)
        : left.Length == 0 && right.Length > 0 && playsBoth(right) ? (right, right)
        : (left, right);

    private static Func<string, bool> PlaysBothSides(List<HomeTheaterDevice> devices) =>
        uuid => devices.FirstOrDefault(d => d.Uuid == uuid) is { } device && !IsSingleSpeaker(device.Project);

    private sealed partial class SettingsWindow
    {
        private static string PickedDevice(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty;

        private static void LinkSpeakerSides(ComboBox left, ComboBox right, Func<string, bool> playsBoth)
        {
            bool filling = false;
            void Follow(ComboBox picked, ComboBox other)
            {
                if (filling) return;
                string wanted = OtherSpeakerSide(PickedDevice(picked), PickedDevice(other), playsBoth);
                if (wanted == PickedDevice(other)) return;
                filling = true;
                other.SelectedItem = other.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == wanted);
                filling = false;
            }
            left.SelectionChanged += (_, _) => Follow(left, right);
            right.SelectionChanged += (_, _) => Follow(right, left);
        }
    }
}
