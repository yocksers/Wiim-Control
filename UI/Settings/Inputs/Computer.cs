using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class InputsPage
        {
            internal Border BuildComputerCard(string ip)
            {
                var wired = new ToggleSwitch { IsChecked = window._owner.IsComputerWired(ip) };
                wired.IsCheckedChanged += (_, _) => window._owner.SetComputerWired(ip, wired.IsChecked == true);
                var outputs = new StackPanel();
                ShowOutputs(ip, outputs);
                var allowAll = Pill("Allow all outputs");
                allowAll.Margin = new Thickness(0, 8, 0, 0);
                allowAll.HorizontalAlignment = HorizontalAlignment.Left;
                allowAll.Click += (_, _) =>
                {
                    window._owner.AllowAllOutputs(ip);
                    ShowOutputs(ip, outputs);
                };
                List<Control> rows =
                [
                    new About(OperatingSystem.IsWindows()
                        ? "While this computer plays through one of these outputs, the volume keys control this WiiM when it's the active device. " +
                          "On a cable input (optical, line in, HDMI, USB…), the WiiM also shows and controls what this computer plays. " +
                          "Each WiiM has its own choice."
                        : "Turn on the outputs that are connected to this WiiM. While this computer plays through one of them, the WiiM shows and " +
                          "controls what this computer plays when it's on a cable input (optical, line in, HDMI, USB…). Each WiiM has its own choice."),
                    Described(ToggleRow("This computer is connected to this WiiM with a cable", wired),
                        "Turn this off if it isn't. This WiiM then never shows what this computer plays while it's on a cable input."),
                    outputs, allowAll
                ];
                if (OperatingSystem.IsLinux())
                    rows.Add(new About("With the desktop's global shortcuts turned on, the volume and media keys control the active WiiM while one of its " +
                                       "outputs is used, and this computer when another one is."));
                return Card("This computer's outputs", rows.ToArray());
            }

            private void ShowOutputs(string ip, StackPanel list)
            {
                var rows = new List<Control>();
                foreach (var (id, name) in window._owner.ActiveOutputDevices())
                {
                    string output = id;
                    var toggle = new ToggleSwitch { IsChecked = window._owner.IsOutputEnabled(ip, id) };
                    toggle.IsCheckedChanged += (_, _) => window._owner.SetOutputEnabled(ip, output, toggle.IsChecked == true);
                    rows.Add(ToggleRow(name, toggle));
                }
                if (rows.Count == 0) rows.Add(Muted("No playback devices found"));
                SetRows(list, rows);
            }
        }
    }
}
