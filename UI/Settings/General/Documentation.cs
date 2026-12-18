using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private static readonly (string Argument, string What)[] DocumentedCommands =
        [
            ("--volume-up", "Turns the volume up one step, the same step as the volume keys."),
            ("--volume-down", "Turns the volume down one step."),
            ("--volume=N", "Sets the volume to N, from 0 to 100. The device's own maximum volume still applies."),
            ("--mute", "Mutes or unmutes."),
            ("--play-pause", "Plays or pauses."),
            ("--next", "Skips to the next track."),
            ("--previous", "Goes back to the previous track."),
            ("--stop", "Stops playback."),
            ("--preset=N", "Plays preset N, as if you pressed it on the device or the remote."),
            ("--input=NAME", "Switches to an input: wifi, bluetooth, optical, coaxial, line-in, hdmi, usb, phono, or the name you gave it. " +
                             "The start of the name is enough."),
            ("--sleep=MINUTES", "Starts the sleep timer, which stops playback after that many minutes. Use off to cancel it."),
            ("--eq=NAME", "Loads an EQ or PEQ preset by name on the current input. Use off to turn the EQ off."),
            ("--dynamic-eq", "Turns Dynamic-EQ on or off."),
            ("--standby", "Puts the device in standby."),
            ("--wake", "Wakes the device from standby on the input it was using."),
            ("--mini-player", "Opens the mini player for the device."),
            ("--big-player", "Opens the big screen player for the device."),
            ("--settings", "Opens the Wiim Control window."),
            ("--status", "Prints the device's state, volume, input and track. See below."),
            ("--device=NAME", "Sends the commands that follow to this device instead of the selected one. Use the name from the Devices page, or its IP address.")
        ];

        private Control BuildDocumentationPage()
        {
            static SelectableTextBlock Code(string text) => new()
            {
                Text = text, FontFamily = new FontFamily("monospace"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4)
            };
            static TextBlock Text(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };

            var commands = new StackPanel();
            foreach (var (argument, what) in DocumentedCommands)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("170,*"), Margin = new Thickness(0, 6) };
                row.Children.Add(new SelectableTextBlock { Text = argument, FontFamily = new FontFamily("monospace"), FontSize = 13, FontWeight = FontWeight.SemiBold });
                var details = new TextBlock { Text = what, TextWrapping = TextWrapping.Wrap };
                Grid.SetColumn(details, 1);
                row.Children.Add(details);
                commands.Children.Add(row);
            }

            var body = new StackPanel
            {
                Children =
                {
                    Card("Commands", commands),
                    Card("Combining commands",
                        Text("Several commands can be given at once. They run in order, and --device applies to every command after it."),
                        Code("--device=\"Kitchen\" --input=wifi --preset=2 --volume=20")),
                    Card("Status for scripts",
                        Text("--status prints one line per value, so scripts can read them:"),
                        Code("device=Living Room\nip=192.168.1.20\nstate=play\nvolume=25\nmuted=no\ninput=Optical\ntitle=…\nartist=…\nalbum=…\ndynamic-eq=off\nsleep-timer=off"))
                }
            };
            return Page("Documentation", null, [], body);
        }
    }
}
