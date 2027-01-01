using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private ConnectionTestCard? _connectionTest;

        private Border ConnectionTestSection() => (_connectionTest ??= new ConnectionTestCard(this)).Card;

        private sealed class ConnectionTestCard
        {
            private static readonly StreamGeometry Exclamation = StreamGeometry.Parse("M10.5,5H13.5V14H10.5ZM10.5,16H13.5V19H10.5Z");
            private readonly SettingsWindow window;
            private readonly StackPanel _rows = new() { Spacing = 8, Margin = new Thickness(0, 12, 0, 0), IsVisible = false };

            public Border Card { get; }

            public ConnectionTestCard(SettingsWindow window)
            {
                this.window = window;
                var test = Pill("Test connections", accent: true);
                test.HorizontalAlignment = HorizontalAlignment.Left;
                test.Click += async (_, _) =>
                {
                    test.IsEnabled = false;
                    try { await RunAsync(); }
                    finally { test.IsEnabled = true; }
                };
                Card = SettingsWindow.Card("Connection test",
                    test, _rows);
            }

            private async Task RunAsync()
            {
                _rows.IsVisible = true;
                SetRows(_rows, [Muted("Testing your devices…")]);
                var planTask = window._owner.FindConnectedSetsAsync();
                var links = await window._owner.TestConnectionsAsync();
                var plan = await planTask;
                SetRows(_rows, [Heading("From this computer"), LinkTable(links)]);
                bool[] direct = await Task.WhenAll(plan.Sets.Select(ShowSetAsync).ToList());
                if (!direct.Contains(true)) foreach (var row in TogetherRows(links)) _rows.Children.Add(row);
                if (plan.SwitchedOff.Count > 0)
                    _rows.Children.Add(Muted(Loc.F("Not tested because they're switched off: {0}. Switch a group on under Saved groups to test it.",
                        string.Join(", ", plan.SwitchedOff))));
            }

            private static TextBlock Heading(string text) => new() { Text = text, Classes = { "heading" }, Margin = new Thickness(0, 12, 0, 0) };

            private async Task<bool> ShowSetAsync(ConnectedSet set)
            {
                var lines = new StackPanel { Spacing = 6 };
                _rows.Children.Add(set.GroupName is { } name ? Loc.Keep(Heading(name)) : Heading(set.Kind == ConnectedKind.Linked ? "Unsaved group" : "Home theater"));
                _rows.Children.Add(Muted(Loc.F("From {0} to {1}", set.Devices[0].Name, string.Join(", ", set.Devices.Skip(1).Select(d => d.Name)))));
                _rows.Children.Add(lines);
                SetRows(lines, [Muted("Testing the connection between these devices…")]);
                var result = await window._owner.RunConnectionCheckAsync(set.HostIp, set.Devices);
                var delays = result.Verdict == ConnectionVerdict.Ready && result.SuggestedMs > 0 ? await window._owner.GetTvDelaysAsync(set.HostIp) : [];
                SetRows(lines, ResultLines(set, result, delays));
                return result.Verdict is not (ConnectionVerdict.NoSpeakers or ConnectionVerdict.Failed);
            }

            private List<Control> ResultLines(ConnectedSet set, ConnectionCheckResult r, List<GroupDelay> delays)
            {
                var lines = new List<Control>();
                switch (r.Verdict)
                {
                    case ConnectionVerdict.NoSpeakers:
                        return [Muted(set.Kind is ConnectedKind.Theater or ConnectedKind.BarTheater
                            ? "There are no speakers to check. Set up the home theater first, and make sure it's switched on."
                            : "Devices that are only linked can't test the connection between each other. Save them as a group and switch it on to test it.")];
                    case ConnectionVerdict.Failed:
                        return [Muted("The check didn't finish. Make sure all devices are switched on, then try again.")];
                    case ConnectionVerdict.Weak:
                        lines.Add(VerdictLine(LinkVerdict.Weak, "Weak connection"));
                        foreach (var speaker in r.WeakSpeakers)
                            lines.Add(new TextBlock { Text = Loc.F("{0} has a weak Wi-Fi signal ({1} dBm).", speaker.Name, speaker.Rssi), TextWrapping = TextWrapping.Wrap });
                        lines.Add(Muted("Move these speakers closer to your router or access point, or remove what's in the way, then check again."));
                        break;
                    case ConnectionVerdict.NeedsImprovement:
                        lines.Add(VerdictLine(LinkVerdict.Weak, "The connection needs improvement"));
                        lines.Add(Muted(set.Kind == ConnectedKind.BarTheater
                            ? r.NetworkType == 1
                                ? "The surrounds are connected directly to the WiiM Bar. If the surround sound cuts out, try connecting them through your router."
                                : "The surrounds are connected through your router. If the surround sound cuts out, try a direct connection to the WiiM Bar."
                            : "The network is too slow for a short delay. If the sound cuts out, move the speakers closer to your router, or use a wired connection."));
                        break;
                    default:
                        lines.Add(VerdictLine(LinkVerdict.Good, "Your connection is ready"));
                        break;
                }
                if (r.Devices is { Count: > 1 } devices)
                    foreach (var device in devices)
                        lines.Add(Muted($"{device.Name}:  {Numbers(device.LossPercent, device.RoundTripMs, device.JitterMs)}"));
                else lines.Add(Muted(Numbers(r.LossPercent, r.RoundTripMs, r.JitterMs)));
                if (r.Verdict == ConnectionVerdict.Ready && r.SuggestedMs > 0) lines.Add(DelayAdvice(set, r.SuggestedMs, delays));
                return lines;
            }

            private Control DelayAdvice(ConnectedSet set, int milliseconds, List<GroupDelay> delays)
            {
                string host = set.Devices[0].Name;
                if (delays.Count == 0)
                    return Muted(Loc.F("The shortest group audio delay that fits is {0} ms. You can set it for {1} under Audio settings, Group audio delay.", milliseconds, host));
                string inputs = string.Join(", ", delays.Select(d => window._owner.InputName(set.HostIp, d.Input)));
                if (delays.All(d => d.Milliseconds == milliseconds))
                    return Muted(Loc.F("The shortest group audio delay that fits is {0} ms. {1} already uses it for {2}.", milliseconds, host, inputs));
                var use = Pill(Loc.F("Use {0} ms", milliseconds));
                var text = Muted(Loc.F("The shortest group audio delay that fits is {0} ms. Use it on {1} for {2}?", milliseconds, host, inputs));
                text.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(use, 1);
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, Children = { text, use } };
                use.Click += async (_, _) =>
                {
                    use.IsEnabled = false;
                    bool ok = true;
                    foreach (var delay in delays) ok &= await window._owner.SetGroupDelayAsync(set.HostIp, delay.Input, milliseconds);
                    use.IsEnabled = true;
                    if (!ok)
                    {
                        await Dialogs.MessageAsync(window, "The device didn't accept the change.", window._scale);
                        return;
                    }
                    use.IsVisible = false;
                    text.Text = Loc.F("Group audio delay is set to {0} ms for stable playback and A/V sync.", milliseconds);
                };
                return row;
            }

            private static string Numbers(double loss, double roundTrip, double jitter) =>
                Loc.F("Packet loss {0} %  ·  round trip {1} ms  ·  jitter {2} ms",
                    loss.ToString("0.0", CultureInfo.CurrentCulture), Math.Round(roundTrip).ToString(CultureInfo.CurrentCulture),
                    Math.Round(jitter).ToString(CultureInfo.CurrentCulture));

            private static Grid LinkTable(List<LinkResult> links)
            {
                var table = new Grid { ColumnDefinitions = new ColumnDefinitions("1.8*,1.8*,1.65*,1.65*,1.05*,2.5*"), ColumnSpacing = 8 };
                void Put(Control cell, int row, int column)
                {
                    Grid.SetRow(cell, row);
                    Grid.SetColumn(cell, column);
                    table.Children.Add(cell);
                }
                table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                string[] titles = ["Device", "Connected by", "Delay", "Variation", "Lost", "Result"];
                string?[] tips =
                [
                    null, null, "How long the device usually takes to answer. Lower is better.",
                    "How much the delay changes from one answer to the next. Lower is better.", "How many of the test signals got no answer.", null
                ];
                for (int i = 0; i < titles.Length; i++)
                {
                    var title = new TextBlock { Text = titles[i], Classes = { "muted", "small" }, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent };
                    if (tips[i] is { } tip) ToolTip.SetTip(title, tip);
                    Put(title, 0, i);
                }
                foreach (var link in links)
                {
                    int row = table.RowDefinitions.Count;
                    table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                    var line = new Border { Height = 1, Background = Palette.Input, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 0, 0) };
                    Grid.SetColumnSpan(line, titles.Length);
                    Put(line, row, 0);
                    var name = new ContentText { Text = link.Name, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
                    Control[] cells = [name, Cell(ConnectedBy(link)), Cell(Milliseconds(link.DelayMs)), Cell(Milliseconds(link.VariationMs)), Cell($"{link.LostPercent:0} %"), VerdictLine(link.Verdict, VerdictText(link.Verdict))];
                    for (int i = 0; i < cells.Length; i++)
                    {
                        cells[i].Margin = new Thickness(0, 19, 0, 8);
                        cells[i].VerticalAlignment = VerticalAlignment.Center;
                        Put(cells[i], row, i);
                    }
                }
                return table;
            }

            private static TextBlock Cell(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

            private static string ConnectedBy(LinkResult link) => link.Wired switch
            {
                null => link.Verdict == LinkVerdict.Unreachable ? "–" : "Unknown",
                true => "Ethernet",
                _ => link.Rssi is int rssi ? $"{Loc.T("Wi-Fi")} · {Loc.T(SignalName(rssi))}" : "Wi-Fi"
            };

            private static string Milliseconds(double? value) => value switch
            {
                null => "–",
                < 1 => "< 1 ms",
                _ => $"{Math.Round(value.Value).ToString(CultureInfo.CurrentCulture)} ms"
            };

            private static string VerdictText(LinkVerdict verdict) => verdict switch
            {
                LinkVerdict.Excellent => "Excellent",
                LinkVerdict.Good => "Good",
                LinkVerdict.Weak => "May cut out",
                _ => "Not reachable"
            };

            private static Grid VerdictLine(LinkVerdict verdict, string text)
            {
                var (color, shape) = verdict switch
                {
                    LinkVerdict.Excellent or LinkVerdict.Good => ("#4CC27A", Icons.Check),
                    LinkVerdict.Weak => ("#E0A040", Exclamation),
                    _ => ("#E5605E", Icons.Close)
                };
                var mark = new Panel
                {
                    Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Top,
                    Children =
                    {
                        new Ellipse { Fill = new SolidColorBrush(Color.Parse(color)) },
                        new PathIcon { Data = shape, Width = 11, Height = 11, Foreground = Brushes.Black }
                    }
                };
                var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(label, 1);
                return new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8, Children = { mark, label } };
            }

            private static List<Control> TogetherRows(List<LinkResult> links)
            {
                var reached = links.Where(l => l.Verdict != LinkVerdict.Unreachable).ToList();
                if (reached.Count < 2) return [];
                var weak = reached.Where(l => l.Verdict == LinkVerdict.Weak).ToList();
                var steady = reached.Except(weak).ToList();
                var rows = new List<Control>
                {
                    WithInfo(Heading("Playing together"), "An estimate from the results above. Switch on a saved group to test the connection between the devices themselves.")
                };
                if (steady.Count > 1)
                    rows.Add(VerdictLine(LinkVerdict.Good, Loc.F("{0} should play well together.", string.Join(", ", steady.Select(l => l.Name)))));
                foreach (var link in weak)
                    rows.Add(VerdictLine(LinkVerdict.Weak, Loc.F(link.Wired == true
                        ? "{0} may drop out in a group. Check its network cable."
                        : "{0} may drop out in a group. Move it closer to the router, or use a network cable.", link.Name)));
                if (steady.Count == 0) rows.Add(Muted("All devices look slow, so the cause may be this computer's own connection."));
                return rows;
            }
        }
    }
}
