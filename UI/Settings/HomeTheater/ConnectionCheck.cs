using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private Control ConnectionCheckSection(string hostIp, List<(string Ip, string Name)> speakers, bool bar)
        {
            var result = new StackPanel { Spacing = 6 };
            var check = Pill("Check connection", accent: true);
            check.HorizontalAlignment = HorizontalAlignment.Left;
            ToolTip.SetTip(check, "Runs a 10-second network test between the front device and its speakers. No sound is played.");
            check.Click += async (_, _) =>
            {
                check.IsEnabled = false;
                result.Children.Clear();
                result.Children.Add(Muted("Checking the connection… This takes about 15 seconds."));
                ConnectionCheckResult outcome;
                try { outcome = await _owner.RunConnectionCheckAsync(hostIp, speakers); }
                catch (OperationCanceledException) { outcome = new ConnectionCheckResult(ConnectionVerdict.Failed, -1, null, 0, 0, 0, []); }
                result.Children.Clear();
                foreach (var line in await ConnectionCheckLinesAsync(hostIp, outcome, bar)) result.Children.Add(line);
                check.IsEnabled = true;
            };
            return new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    Muted(bar
                        ? "Tests the connection between your WiiM Bar and its surround speakers, and finds the best group audio delay for stable playback " +
                          "and A/V sync."
                        : "Tests the connection between the front device and its center and surround speakers, and finds the best group audio delay " +
                          "for stable playback and A/V sync."),
                    check, result
                }
            };
        }

        private async Task<List<Control>> ConnectionCheckLinesAsync(string hostIp, ConnectionCheckResult r, bool bar)
        {
            var lines = new List<Control>();
            TextBlock Line(string text, bool strong = false) => new()
            {
                Text = text, TextWrapping = TextWrapping.Wrap, FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal
            };
            switch (r.Verdict)
            {
                case ConnectionVerdict.NoSpeakers:
                    lines.Add(Muted("There are no speakers to check. Set up the home theater first, and make sure it's switched on."));
                    return lines;
                case ConnectionVerdict.Failed:
                    lines.Add(Muted("The check didn't finish. Make sure all devices are switched on, then try again."));
                    return lines;
                case ConnectionVerdict.Weak:
                    lines.Add(Line(Loc.T("Weak connection"), strong: true));
                    foreach (var speaker in r.WeakSpeakers)
                        lines.Add(Line(Loc.F("{0} has a weak Wi-Fi signal ({1} dBm).", speaker.Name, speaker.Rssi)));
                    lines.Add(Muted("Move these speakers closer to your router or access point, or remove what's in the way, then check again."));
                    break;
                case ConnectionVerdict.NeedsImprovement:
                    lines.Add(Line(Loc.T("The connection needs improvement"), strong: true));
                    lines.Add(Muted(bar
                        ? r.NetworkType == 1
                            ? "The surrounds are connected directly to the WiiM Bar. If the surround sound cuts out, try connecting them through your router."
                            : "The surrounds are connected through your router. If the surround sound cuts out, try a direct connection to the WiiM Bar."
                        : "The network is too slow for a short delay. If the sound cuts out, move the speakers closer to your router, or use a wired connection."));
                    break;
                default:
                    bool applied = r.SuggestedMs > 0 && await _owner.ApplySuggestedGroupDelayAsync(hostIp, r.SuggestedMs);
                    lines.Add(Line(Loc.T("Your connection is ready"), strong: true));
                    lines.Add(Line(applied
                        ? Loc.F("Group audio delay is set to {0} ms for stable playback and A/V sync.", r.SuggestedMs)
                        : Loc.F("The best group audio delay is {0} ms. Set it under Audio settings, Group audio delay.", r.SuggestedMs)));
                    break;
            }
            lines.Add(Muted(Loc.F("Packet loss {0} %  ·  round trip {1} ms  ·  jitter {2} ms",
                r.LossPercent.ToString("0.0", CultureInfo.CurrentCulture), Math.Round(r.RoundTripMs).ToString(CultureInfo.CurrentCulture),
                Math.Round(r.JitterMs).ToString(CultureInfo.CurrentCulture))));
            return lines;
        }
    }
}
