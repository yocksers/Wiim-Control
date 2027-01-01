using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed class StreamingServicesPage(SettingsWindow window)
        {
            private const int SettingChecks = 6;
            private static readonly TimeSpan SettingCheckInterval = TimeSpan.FromMilliseconds(700);

            private readonly TextBlock _status = Subtitle();
            private readonly ComboBox _cboAmp = new FitComboBox();
            private readonly StackPanel _body = new() { Spacing = 16 };
            private int _version;
            private Border? _spotifyCard;
            private readonly Grid _spotifyLinkedRow = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 4, 0, 4) };
            private readonly TextBlock _spotifyLinkedText = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };

            private Border SpotifyCard()
            {
                if (_spotifyCard == null)
                {
                    var toggle = new ToggleSwitch { IsChecked = window._owner.SpotifyEnabled };
                    toggle.IsCheckedChanged += (_, _) =>
                    {
                        window._owner.SpotifyEnabled = toggle.IsChecked == true;
                        ApplySpotifyLink();
                    };
                    var unlink = Pill("Unlink");
                    ToolTip.SetTip(unlink, "Remove the link to your Spotify account from Wiim Control");
                    unlink.Click += async (_, _) =>
                    {
                        if (!await Dialogs.ConfirmAsync(window, "Unlink your Spotify account from Wiim Control? You can link it again on the Spotify page.", window._scale)) return;
                        window._owner.UnlinkSpotify();
                        ApplySpotifyLink();
                    };
                    _spotifyLinkedRow.Children.Add(_spotifyLinkedText);
                    Grid.SetColumn(unlink, 1);
                    _spotifyLinkedRow.Children.Add(unlink);
                    _spotifyCard = Card("Wiim Control - Spotify",
                        Described(ToggleRow("Use Spotify in Wiim Control", toggle),
                            "Adds a Spotify page under Music Services in the menu. There you link your own Spotify developer account, then search, browse " +
                              "and play Spotify on your WiiM devices or in the Spotify app on this computer. Playing needs Spotify Premium."),
                        _spotifyLinkedRow);
                }
                ApplySpotifyLink();
                return _spotifyCard;
            }

            private Border? _tidalCard;
            private readonly Grid _tidalLinkedRow = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 4, 0, 4) };
            private readonly TextBlock _tidalLinkedText = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };

            private Border TidalCard()
            {
                if (_tidalCard == null)
                {
                    var toggle = new ToggleSwitch { IsChecked = window._owner.TidalEnabled };
                    toggle.IsCheckedChanged += (_, _) =>
                    {
                        window._owner.TidalEnabled = toggle.IsChecked == true;
                        ApplyTidalLink();
                    };
                    var unlink = Pill("Unlink");
                    ToolTip.SetTip(unlink, "Remove the link to your TIDAL account from Wiim Control");
                    unlink.Click += async (_, _) =>
                    {
                        if (!await Dialogs.ConfirmAsync(window, "Unlink your TIDAL account from Wiim Control? You can link it again on the TIDAL page.", window._scale)) return;
                        window._owner.UnlinkTidal();
                        ApplyTidalLink();
                    };
                    _tidalLinkedRow.Children.Add(_tidalLinkedText);
                    Grid.SetColumn(unlink, 1);
                    _tidalLinkedRow.Children.Add(unlink);
                    _tidalCard = Card("Wiim Control - TIDAL",
                        Described(ToggleRow("Use TIDAL in Wiim Control", toggle),
                            "Adds a TIDAL page under Music Services in the menu. There you link your own TIDAL developer app, then search, browse " +
                              "and play TIDAL on your WiiM devices. The device plays with the TIDAL account signed in on it in the WiiM Home app."),
                        _tidalLinkedRow);
                }
                ApplyTidalLink();
                return _tidalCard;
            }

            private Border? _deezerCard;

            private Border DeezerCard()
            {
                if (_deezerCard == null)
                {
                    var toggle = new ToggleSwitch { IsChecked = window._owner.DeezerEnabled };
                    toggle.IsCheckedChanged += (_, _) => window._owner.DeezerEnabled = toggle.IsChecked == true;
                    _deezerCard = Card("Wiim Control - Deezer",
                        Described(ToggleRow("Use Deezer in Wiim Control", toggle),
                            "Adds a Deezer page under Music Services in the menu, where you search and browse Deezer and play it on your WiiM devices. " +
                              "Nothing needs linking: the device plays with the Deezer account signed in on it in the WiiM Home app, and full songs need a paid Deezer plan. " +
                              "Your own Deezer favorites and playlists can't be shown, because Deezer doesn't give other programs access to them."));
                }
                return _deezerCard;
            }

            private Border? _plexCard;

            private Border PlexCard()
            {
                if (_plexCard == null)
                {
                    var toggle = new ToggleSwitch { IsChecked = window._owner.PlexEnabled };
                    toggle.IsCheckedChanged += (_, _) => window._owner.PlexEnabled = toggle.IsChecked == true;
                    _plexCard = Card("Wiim Control - Plex",
                        Described(ToggleRow("Use Plex in Wiim Control", toggle),
                            "Adds a Plex page under Music Services in the menu. There you sign in with your Plex account, then browse, search and play " +
                              "the music on your Plex Media Server on your WiiM devices or on this computer. The device streams straight from your server."));
                }
                return _plexCard;
            }

            private Border? _embyCard;

            private Border EmbyCard()
            {
                if (_embyCard == null)
                {
                    var toggle = new ToggleSwitch { IsChecked = window._owner.EmbyMusicEnabled };
                    toggle.IsCheckedChanged += (_, _) => window._owner.EmbyMusicEnabled = toggle.IsChecked == true;
                    _embyCard = Card("Wiim Control - Emby / Jellyfin",
                        Described(ToggleRow("Use Emby and Jellyfin in Wiim Control", toggle),
                            "Adds a page under Music Services in the menu, named after your server: Emby or Jellyfin. There you add one or more servers, " +
                              "then browse your favourites, artists, albums and playlists, make Instant Mixes and play them on your WiiM devices or on this computer."));
                }
                return _embyCard;
            }

            private void ApplyTidalLink()
            {
                var owner = window._owner;
                _tidalLinkedRow.IsVisible = owner.TidalEnabled && owner.TidalLinked;
                _tidalLinkedText.Text = owner.TidalUser.Length > 0 ? $"Linked to TIDAL as {owner.TidalUser}" : "Linked to TIDAL";
            }

            private void ApplySpotifyLink()
            {
                var owner = window._owner;
                _spotifyLinkedRow.IsVisible = owner.SpotifyEnabled && owner.SpotifyLinked;
                _spotifyLinkedText.Text = owner.SpotifyUser.Length > 0 ? $"Linked to Spotify as {owner.SpotifyUser}" : "Linked to Spotify";
            }

            private static Control Divider(string title, string detail, bool first = false)
            {
                var line = new Border { Height = 1, Background = Palette.Input, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
                Grid.SetColumn(line, 1);
                var heading = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                    Children = { new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center }, line }
                };
                return new StackPanel { Spacing = 2, Margin = new Thickness(0, first ? 0 : 16, 0, -4), Children = { Described(heading, detail) } };
            }

            private void AddWiimControlCards()
            {
                _body.Children.Add(Divider("Wiim Control", "These settings are for this app and are the same for all devices. Each service you switch on gets its own page under Music Services."));
                _body.Children.Add(SpotifyCard());
                _body.Children.Add(TidalCard());
                _body.Children.Add(DeezerCard());
                _body.Children.Add(PlexCard());
                _body.Children.Add(EmbyCard());
            }

            public void FillDevices() => window.FillAmpCombo(_cboAmp);

            public Control Build()
            {
                ToolTip.SetTip(_cboAmp, "The device to change");
                _cboAmp.SelectionChanged += async (_, _) => { if (!window._loading) await LoadAsync(); };
                var page = window.Page("Streaming Services", _status, [], _body, subtitleBelow: true, secondRow: [_cboAmp]);
                page.PropertyChanged += async (_, e) =>
                {
                    if (e.Property == IsVisibleProperty && page.IsVisible) await LoadAsync();
                };
                return page;
            }

            private async Task LoadAsync()
            {
                int version = ++_version;
                if (AmpOf(_cboAmp) is not { } ip)
                {
                    _body.Children.Clear();
                    _body.Children.Add(Divider("WiiM device", "These settings are stored on the device picked above.", first: true));
                    _body.Children.Add(Muted("Add a WiiM device on the Devices page first."));
                    AddWiimControlCards();
                    return;
                }
                _status.Text = "Loading…";
                var servicesTask = window._owner.GetStreamServicesAsync(ip);
                var castTask = window._owner.GetGoogleCastAsync(ip);
                var configTasks = StreamServiceConfigSources.ToDictionary(c => c.Service, c => window._owner.GetStreamServiceConfigAsync(ip, c.Source));
                await Task.WhenAll([servicesTask, castTask, .. configTasks.Values]);
                var services = servicesTask.Result;
                bool squeezeliteOn = services?.Any(s => s.Id == SqueezeliteService && s.Active) == true;
                var squeezelite = squeezeliteOn ? await window._owner.GetSqueezeliteStateAsync(ip) : null;
                if (version != _version) return;
                _status.Text = string.Empty;
                _body.Children.Clear();
                _body.Children.Add(Divider("WiiM device", "These settings are stored on the device picked above.", first: true));
                if (services == null && castTask.Result == null)
                {
                    _body.Children.Add(Muted("The device didn't answer. Check that it's switched on and reachable."));
                    AddWiimControlCards();
                    return;
                }
                var rows = new List<Control>();
                foreach (var (id, name, active) in services ?? [])
                {
                    string service = id;
                    bool spotify = service == "SpotifyConnect";
                    rows.Add(SettingToggle(name, active, on => window._owner.SetStreamServiceActiveAsync(ip, service, on),
                        () => window._owner.GetStreamServiceActiveAsync(ip, service), reload: service == SqueezeliteService || spotify));
                    if (configTasks.TryGetValue(service, out var configTask) && configTask.Result is { } config && (active || !spotify))
                        rows.AddRange(ServiceSettingRows(ip, StreamServiceConfigSources.First(c => c.Service == service).Source, config));
                    if (service == SqueezeliteService && squeezelite != null)
                    {
                        var reconnect = SettingToggle("Reconnect automatically", squeezelite.AutoConnect, on => window._owner.SetSqueezeliteAutoConnectAsync(ip, on),
                            async () => (await window._owner.GetSqueezeliteStateAsync(ip))?.AutoConnect);
                        reconnect.Margin = new Thickness(24, 0, 0, 0);
                        rows.Add(reconnect);
                    }
                }
                if (rows.Count == 0) rows.Add(Muted("This device has no streaming services that can be switched on or off."));
                else rows.Insert(0, new About("Enable services available for the WiiM device to play."));
                _body.Children.Add(Card("Streaming services", rows.ToArray()));
                if (castTask.Result is bool cast)
                    _body.Children.Add(Card("Google Cast",
                        SettingToggle("Google Cast", cast, on => window._owner.SetGoogleCastAsync(ip, on), () => window._owner.GetGoogleCastAsync(ip))));
                if (services is { Count: > 0 } && window._owner._knownDevices.Count > 1)
                {
                    var copy = Pill("Use these settings on all devices");
                    copy.HorizontalAlignment = HorizontalAlignment.Left;
                    ToolTip.SetTip(copy, "Switch the same streaming services on and off on your other devices");
                    copy.Click += async (_, _) => await CopyToAllAsync(ip, copy);
                    _body.Children.Add(copy);
                }
                AddWiimControlCards();
            }

            private static readonly (string Value, string Label)[] TidalQualities =
                [("LOW", "Low"), ("HIGH", "High"), ("LOSSLESS", "Lossless"), ("HI_RES", "Hi-Res"), ("AUTO", "Automatic")];

            private IEnumerable<Control> ServiceSettingRows(string ip, string source, System.Text.Json.Nodes.JsonObject config)
            {
                var rows = new List<Control>();
                bool? Flag(string key) => config[key] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue(out bool on) ? on : null;
                void AddToggle(string key, string text, string tip)
                {
                    if (Flag(key) is not { } on) return;
                    var row = SettingToggle(text, on, wanted => window._owner.SetStreamServiceConfigAsync(ip, source, key, wanted),
                        () => window._owner.GetStreamServiceFlagAsync(ip, source, key));
                    Described(row, tip);
                    rows.Add(row);
                }
                switch (source)
                {
                    case "SpotifyConnect":
                        AddToggle("loudnessNormalization", "Loudness normalisation", "Keep all Spotify tracks at a similar volume");
                        AddToggle("smartPlay", "Smart Play", "Press play on an idle WiiM to continue your last Spotify session: the track, queue and position");
                        break;
                    case "Tidal":
                        if (config["quality"] is System.Text.Json.Nodes.JsonValue q && q.TryGetValue(out string? quality)) rows.Add(TidalQualityRow(ip, quality));
                        AddToggle("autoplay", "TIDAL autoplay", "Keep playing similar music from TIDAL when the album or playlist ends");
                        break;
                    case "Qobuz":
                        AddToggle("autoplay", "Qobuz autoplay", "Keep playing similar music from Qobuz when the album or playlist ends");
                        break;
                }
                foreach (var row in rows) row.Margin = new Thickness(24, 0, 0, 0);
                return rows;
            }

            private Grid TidalQualityRow(string ip, string current)
            {
                var choices = TidalQualities.ToList();
                if (!choices.Any(c => c.Value == current)) choices.Add((current, current));
                var box = new FitComboBox();
                foreach (var (value, label) in choices) box.Items.Add(new ComboBoxItem { Content = label, Tag = value });
                box.SelectedIndex = choices.FindIndex(c => c.Value == current);
                string shown = current;
                bool reverting = false;
                box.SelectionChanged += async (_, _) =>
                {
                    if (reverting || (box.SelectedItem as ComboBoxItem)?.Tag is not string wanted || wanted == shown) return;
                    box.IsEnabled = false;
                    bool ok = await window._owner.SetStreamServiceConfigAsync(ip, "Tidal", "quality", wanted) &&
                              await ConfirmedTextAsync(() => window._owner.GetStreamServiceTextAsync(ip, "Tidal", "quality"), wanted);
                    box.IsEnabled = true;
                    if (ok)
                    {
                        shown = wanted;
                        return;
                    }
                    reverting = true;
                    box.SelectedIndex = choices.FindIndex(c => c.Value == shown);
                    reverting = false;
                    await Dialogs.MessageAsync(window, "The device didn't accept the change.", window._scale);
                };
                var row = LabeledRow("TIDAL quality", box);
                Described(row, "The quality the WiiM plays TIDAL in. Hi-Res needs a TIDAL plan that includes it, and Automatic isn't available in every country.");
                return row;
            }

            private static async Task<bool> ConfirmedTextAsync(Func<Task<string?>> read, string wanted)
            {
                for (int i = 0; i < SettingChecks; i++)
                {
                    if (await read() == wanted) return true;
                    await Task.Delay(SettingCheckInterval);
                }
                return false;
            }

            private Grid SettingToggle(string text, bool value, Func<bool, Task<bool>> apply, Func<Task<bool?>> read, bool reload = false)
            {
                var toggle = new ToggleSwitch { IsChecked = value };
                bool reverting = false;
                toggle.IsCheckedChanged += async (_, _) =>
                {
                    if (reverting) return;
                    bool wanted = toggle.IsChecked == true;
                    toggle.IsEnabled = false;
                    bool ok = await apply(wanted) && await ConfirmedAsync(read, wanted);
                    toggle.IsEnabled = true;
                    if (!ok)
                    {
                        reverting = true;
                        toggle.IsChecked = !wanted;
                        reverting = false;
                        await Dialogs.MessageAsync(window, "The device didn't accept the change.", window._scale);
                        return;
                    }
                    if (reload) await LoadAsync();
                };
                return ToggleRow(text, toggle);
            }

            private static async Task<bool> ConfirmedAsync(Func<Task<bool?>> read, bool wanted)
            {
                for (int i = 0; i < SettingChecks; i++)
                {
                    if (await read() == wanted) return true;
                    await Task.Delay(SettingCheckInterval);
                }
                return false;
            }

            private async Task CopyToAllAsync(string ip, Button copy)
            {
                var others = window._owner._knownDevices.Where(d => d.Ip != ip).ToList();
                if (others.Count == 0 || !await Dialogs.ConfirmAsync(window,
                        $"Switch the streaming services on and off on {(others.Count == 1 ? others[0].Name : $"your {others.Count} other devices")} the same way as on {window.DeviceName(ip)}?",
                        window._scale)) return;
                copy.IsEnabled = false;
                _status.Text = "Copying the settings…";
                var wanted = await window._owner.GetStreamServicesAsync(ip);
                var failed = new List<string>();
                foreach (var device in others)
                {
                    var theirs = await window._owner.GetStreamServicesAsync(device.Ip);
                    if (theirs == null || wanted == null)
                    {
                        failed.Add(device.Name);
                        continue;
                    }
                    foreach (var service in wanted)
                        if (theirs.FirstOrDefault(t => t.Id == service.Id) is { Id: not null } current && current.Active != service.Active &&
                            !await window._owner.SetStreamServiceActiveAsync(device.Ip, service.Id, service.Active))
                        {
                            failed.Add(device.Name);
                            break;
                        }
                }
                copy.IsEnabled = true;
                _status.Text = string.Empty;
                await Dialogs.MessageAsync(window, failed.Count == 0
                    ? "The other devices now use the same streaming services."
                    : $"These devices didn't accept all the changes: {string.Join(", ", failed)}.", window._scale);
            }
        }
    }
}
