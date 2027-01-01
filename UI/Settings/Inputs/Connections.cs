using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private static string ArcHelp(string arc) => Loc.F(
            "Check that the HDMI cable is in the TV's {0} port, that the TV is switched on, and that HDMI-CEC and {0} are switched on in the TV's settings.", arc);

        private string ConnectionText(string ip, InputConnection c)
        {
            string arc = _owner.ArcName(ip);
            if (c.Cable == false) return Loc.T("No cable");
            if (ArcMissing(c)) return Loc.F("Not connected to the TV over {0}", arc);
            var parts = new List<string>();
            if (c.Arc == true) parts.Add(Loc.F("Connected to the TV over {0}", arc));
            else if (c.Cable == true) parts.Add(Loc.T("Cable connected"));
            string? signal = c.Signal switch
            {
                SignalPlaying => Loc.T("Sound"),
                SignalSilent => Loc.T("No sound"),
                SignalChecking => Loc.T("Checking…"),
                null => null,
                _ => Loc.T("No signal")
            };
            if (signal != null) parts.Add(signal);
            return parts.Count > 0 ? string.Join("  ·  ", parts) : Loc.T("Unknown");
        }

        private sealed partial class InputsPage
        {
            private Border? BuildConnectionsCard(string ip, List<InputConnection> connections)
            {
                var rows = new List<Control>();
                foreach (var c in connections)
                {
                    string name = window._owner.InputName(ip, c.Mode);
                    if (c.Name.Length > 0 && !c.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && !c.Name.Equals(c.Mode, StringComparison.OrdinalIgnoreCase))
                        name = $"{name} ({c.Name})";
                    bool problem = c.Cable == false || ArcMissing(c);
                    var state = new TextBlock
                    {
                        Text = window.ConnectionText(ip, c), Classes = { problem ? "dim" : "muted" }, VerticalAlignment = VerticalAlignment.Center,
                        TextWrapping = TextWrapping.Wrap
                    };
                    rows.Add(LabeledRow(name, state));
                    if (ArcMissing(c)) rows.Add(Muted(ArcHelp(window._owner.ArcName(ip))));
                }
                if (rows.Count == 0) return null;
                rows.Add(new About("Shows which inputs have a cable plugged in, and whether sound is arriving on the inputs the device is listening to."));
                return Card("Connections", rows.ToArray());
            }
        }
    }
}
