using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class LoudnessPage
        {
            private const int FitSlots = 10;
            private readonly TextBlock _fitLegend = new() { Classes = { "muted" }, TextWrapping = TextWrapping.Wrap };

            private sealed record FitPlan(string Ip, bool RoomFit, string Source, string Profile, bool Split, Dictionary<int, PeqBand[]> Channels);

            private readonly Button _fitCalculate = Pill("Calculate", accent: true);
            private readonly Button _fitApply = Pill("Apply", accent: true);
            private readonly Button _fitDiscard = Pill("Discard");
            private readonly TextBlock _fitStatus = new() { Classes = { "muted" }, TextWrapping = TextWrapping.Wrap };
            private readonly StackPanel _fitPreview = new() { Spacing = 8, IsVisible = false };
            private readonly PeqGraph _fitGraph = new() { Height = 220, Editable = false };
            private readonly TextBlock _fitSummary = new() { TextWrapping = TextWrapping.Wrap, Classes = { "accent" } };
            private readonly TextBlock _fitTable = new() { FontFamily = new FontFamily("Consolas, Menlo, monospace"), TextWrapping = TextWrapping.Wrap };
            private FitPlan? _fitPlan;

            private Control BuildFitPanel()
            {
                var body = new StackPanel { IsVisible = false, Margin = new Thickness(0, 4, 0, 0) };
                var chevron = new PathIcon { Data = Icons.ChevronDown, Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center };
                var header = new Button
                {
                    Padding = new Thickness(0, 6), Background = Brushes.Transparent, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left,
                    Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 8,
                        Children = { new TextBlock { Text = "Free bands for Dynamic-EQ", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }, chevron }
                    }
                };
                header.Click += (_, _) =>
                {
                    body.IsVisible = !body.IsVisible;
                    chevron.Data = body.IsVisible ? Icons.ChevronUp : Icons.ChevronDown;
                };
                body.Children.Add(BuildFitContent());
                return new StackPanel { Margin = new Thickness(0, 10, 0, 0), Children = { header, body } };
            }

            private Control BuildFitContent()
            {
                _fitCalculate.Click += async (_, _) => await CalculateFitAsync();
                _fitApply.Click += async (_, _) => await ApplyFitAsync();
                _fitDiscard.Click += (_, _) => ClearFit("Discarded. Nothing was changed on the device.");
                ShowFitTexts(deep: false);
                _fitPreview.Children.Add(_fitGraph);
                _fitPreview.Children.Add(_fitLegend);
                _fitPreview.Children.Add(_fitSummary);
                _fitPreview.Children.Add(_fitTable);
                _fitPreview.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _fitApply, _fitDiscard } });
                return new StackPanel
                {
                    Children =
                    {
                        Muted("Calculates a version of the EQ chosen above (PEQ for the input that's playing, or RoomFit) with fewer bands, " +
                              "so the bands Dynamic-EQ uses are free and none of your correction is lost while Dynamic-EQ is on. You see a preview first; " +
                              "nothing changes on the device until you press Apply."),
                        new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), Children = { _fitCalculate } },
                        _fitStatus, _fitPreview
                    }
                };
            }

            private static int FitBandsFor(bool deep) => FitSlots - (deep ? 3 : 2);

            private void ShowFitTexts(bool deep)
            {
                int bands = FitBandsFor(deep);
                ToolTip.SetTip(_fitCalculate, $"Calculate a {bands}-band version of the EQ chosen above and show it before anything changes");
                ToolTip.SetTip(_fitApply, $"Write the {bands}-band version to the device");
                _fitLegend.Text = $"Dashed: your current EQ. Solid: the {bands}-band version.";
            }

            private void ClearFit(string status = "")
            {
                _fitPlan = null;
                _fitPreview.IsVisible = false;
                _fitStatus.Text = status;
            }

            private static PeqBand[] PlaceFit(PeqBand[] original, PeqFit fit, int[] free)
            {
                var result = original.ToArray();
                var slots = Enumerable.Range(0, result.Length).Where(i => !free.Contains(i)).ToList();
                for (int i = 0; i < slots.Count; i++)
                    result[slots[i]] = i < fit.Bands.Length ? fit.Bands[i] : result[slots[i]] with { Filter = PeqFilter.Off, Gain = 0 };
                foreach (int index in free) result[index] = result[index] with { Filter = PeqFilter.Off, Gain = 0 };
                return result;
            }

            private static string FitLine(int number, PeqBand band) => band.Filter == PeqFilter.Off
                ? string.Create(CultureInfo.InvariantCulture, $"{number,2}  Off (free for Dynamic-EQ)")
                : string.Create(CultureInfo.InvariantCulture,
                    $"{number,2}  {FilterName(band.Filter),-10} {FormatHz(band.Frequency),9}  {band.Gain,6:+0.0;-0.0;0.0} dB  Q {band.Q:0.00}");

            private static string FilterName(PeqFilter filter) => filter switch
            {
                PeqFilter.LowShelf => "Low shelf", PeqFilter.HighShelf => "High shelf", PeqFilter.LowPass => "Low pass", PeqFilter.HighPass => "High pass", _ => "Peak"
            };

            private async Task CalculateFitAsync()
            {
                if (Ip is not { } ip) return;
                var settings = window._owner.LoudnessFor(ip);
                if (settings.On)
                {
                    ClearFit("Turn Dynamic-EQ off first, so your complete EQ can be read. You can turn it on again after applying.");
                    return;
                }
                bool roomFit = settings.UseRoomFit;
                int[] free = settings.DeepBass
                    ? [(roomFit ? settings.RoomFitBass : settings.BassBand) - 1, (roomFit ? settings.RoomFitTreble : settings.TrebleBand) - 1,
                        (roomFit ? settings.RoomFitDeep : settings.DeepBand) - 1]
                    : [(roomFit ? settings.RoomFitBass : settings.BassBand) - 1, (roomFit ? settings.RoomFitTreble : settings.TrebleBand) - 1];
                int fitBands = FitBandsFor(settings.DeepBass);
                ClearFit("Reading the EQ…");
                _fitCalculate.IsEnabled = false;
                try
                {
                    bool split;
                    string source = string.Empty, profile = string.Empty, what;
                    Dictionary<int, PeqBand[]> channels;
                    if (roomFit)
                    {
                        if (await window._owner.GetRoomFitStateAsync(ip) is not { } state)
                        {
                            ClearFit("The device didn't answer. Check that it's switched on and reachable.");
                            return;
                        }
                        if (!state.Enabled)
                        {
                            ClearFit("RoomFit is off on this device, so there's nothing to fit.");
                            return;
                        }
                        split = state.Left != null && state.Right != null;
                        channels = split ? new() { [1] = state.Left!, [2] = state.Right! } : new() { [0] = state.Stereo };
                        profile = state.Active;
                        what = profile.Length > 0 ? $"RoomFit \"{profile}\"" : "RoomFit";
                    }
                    else
                    {
                        source = (await window._owner.GetEqStateAsync(ip))?.Source ?? string.Empty;
                        if (source.Length == 0 || await window._owner.GetPeqStateAsync(ip, source) is not { } peq)
                        {
                            ClearFit("The device didn't answer. Check that it's switched on and reachable.");
                            return;
                        }
                        if (!peq.Enabled)
                        {
                            ClearFit($"PEQ is off for {window._owner.InputName(ip, source)}, so there's nothing to fit.");
                            return;
                        }
                        split = peq.Split;
                        channels = split ? new() { [1] = peq.Left, [2] = peq.Right } : new() { [0] = peq.Stereo };
                        what = $"PEQ for {window._owner.InputName(ip, source)}";
                    }
                    channels = channels.ToDictionary(c => c.Key, c => c.Value.Take(FitSlots).ToArray());
                    if (channels.Values.Any(b => b.Length < FitSlots))
                    {
                        ClearFit("The device sent fewer bands than expected.");
                        return;
                    }
                    _fitStatus.Text = $"Calculating a {fitBands}-band version of {what}…";
                    var fits = await Task.Run(() => channels.ToDictionary(c => c.Key, c => PeqCompress.Fit(c.Value, fitBands)));
                    if (Ip != ip) return;
                    if (fits.Values.Any(f => f == null))
                    {
                        ClearFit($"These filters can't be combined into {fitBands} bands. Only peak filters can be merged.");
                        return;
                    }
                    var placed = channels.ToDictionary(c => c.Key, c => PlaceFit(c.Value, fits[c.Key]!, free));
                    _fitPlan = new FitPlan(ip, roomFit, source, profile, split, placed);
                    int first = channels.Keys.Min();
                    _fitGraph.Bands = placed[first];
                    _fitGraph.CompareBands = channels[first];
                    _fitGraph.ResetZoom();
                    string Errors(PeqFit fit) => string.Create(CultureInfo.InvariantCulture,
                        $"largest difference {fit.MaxError:0.0#} dB (at {FormatHz(fit.MaxErrorAt)}), average {fit.AverageError:0.0#} dB");
                    string freed = free.Length == 3
                        ? $"Bands {free[0] + 1}, {free[1] + 1} and {free[2] + 1} become free."
                        : $"Bands {free[0] + 1} and {free[1] + 1} become free.";
                    _fitSummary.Text = split
                        ? $"{what}: left {Errors(fits[1]!)}; right {Errors(fits[2]!)}. {freed}"
                        : $"{what}: {Errors(fits[0]!)}. {freed}";
                    _fitTable.Text = string.Join("\n", placed.Select(c =>
                        (split ? (c.Key == 1 ? "Left\n" : "Right\n") : string.Empty) +
                        string.Join("\n", c.Value.Select((band, i) => FitLine(i + 1, band)))));
                    _fitStatus.Text = roomFit
                        ? "Preview only. Apply writes it to the device and keeps the profile active; loading the RoomFit profile again brings back the original bands."
                        : "Preview only. Apply writes it to the device.";
                    _fitPreview.IsVisible = true;
                }
                finally { _fitCalculate.IsEnabled = true; }
            }

            private async Task ApplyFitAsync()
            {
                if (_fitPlan is not { } plan || Ip != plan.Ip) return;
                if (window._owner.LoudnessFor(plan.Ip).On)
                {
                    ClearFit("Dynamic-EQ was turned on in the meantime. Turn it off and calculate again.");
                    return;
                }
                _fitApply.IsEnabled = _fitDiscard.IsEnabled = false;
                bool ok = true;
                try
                {
                    foreach (var (channel, bands) in plan.Channels)
                    {
                        var indexed = bands.Select((band, i) => (i, band)).ToList();
                        ok &= plan.RoomFit
                            ? await window._owner.SetRoomFitBandsAsync(plan.Ip, plan.Split, channel, indexed, plan.Profile.Length > 0 ? plan.Profile : null)
                            : await window._owner.SetPeqBandsAsync(plan.Ip, plan.Source, plan.Split, channel, indexed);
                    }
                }
                finally { _fitApply.IsEnabled = _fitDiscard.IsEnabled = true; }
                if (!ok)
                {
                    _fitStatus.Text = "The device didn't accept all of the new bands. Check that it's switched on and reachable.";
                    return;
                }
                window.OnEqualizerChanged(plan.Ip);
                ClearFit("Applied. Turn Dynamic-EQ on to use the free bands.");
            }
        }
    }
}
