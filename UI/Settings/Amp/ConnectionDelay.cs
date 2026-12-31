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
        private sealed partial class AmpPage
        {
            private static readonly StreamGeometry Exclamation = StreamGeometry.Parse("M10.5,5H13.5V14H10.5ZM10.5,16H13.5V19H10.5Z");
            private readonly StackPanel _linkRows = new() { Spacing = 8 };
            private readonly StackPanel _theaterHost = new();
            private StackPanel? _connectionCards;

            private StackPanel ConnectionDelayCards() => _connectionCards ??= BuildConnectionDelayCards();

            private StackPanel BuildConnectionDelayCards()
            {
                var test = Pill("Test connections", accent: true);
                test.HorizontalAlignment = HorizontalAlignment.Left;
                test.Margin = new Thickness(0, 4, 0, 0);
                test.Click += async (_, _) =>
                {
                    test.IsEnabled = false;
                    try { await TestConnectionsAsync(); }
                    finally { test.IsEnabled = true; }
                };
                return new StackPanel
                {
                    Children =
                    {
                        Card("Connection delay",
                            Muted("Measures how quickly your devices answer this computer over the network, and how steady the connection is. " +
                                  "It takes a few seconds, and no sound is played."),
                            test, _linkRows),
                        _theaterHost
                    }
                };
            }

            private async Task TestConnectionsAsync()
            {
                _theaterHost.Children.Clear();
                _linkRows.Margin = new Thickness(0, 12, 0, 0);
                if (window._owner.KnownDeviceCount == 0)
                {
                    SetRows(_linkRows, [Muted("Add a WiiM device on the Devices page first.")]);
                    return;
                }
                SetRows(_linkRows, [Muted("Testing your devices…")]);
                var theaterTask = window._owner.GetTheaterLinksAsync();
                var links = await window._owner.TestConnectionsAsync();
                SetRows(_linkRows, [LinkTable(links), .. TogetherRows(links)]);
                foreach (var theater in await theaterTask)
                    _theaterHost.Children.Add(Card("WiiM home theater",
                        window.ConnectionCheckSection(theater.FrontIp, theater.Speakers, theater.Bar)));
            }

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
                    new TextBlock { Text = "Playing together", Classes = { "heading" }, Margin = new Thickness(0, 12, 0, 0) },
                    Muted("An estimate from the results above. WiiM devices can't test the connection between each other when they're linked, only in a WiiM home theater.")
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
