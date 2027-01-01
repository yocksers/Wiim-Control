using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow : Window
    {
        private Control BuildDevicesPage()
        {
            var btnDiscover = Pill("Discover");
            var btnAdd = Pill("Add Device");
            btnDiscover.Click += async (_, _) =>
            {
                btnDiscover.IsEnabled = false;
                btnDiscover.Content = "Searching…";
                int? added;
                try { added = await _owner.DiscoverAndChooseAsync(this); }
                finally
                {
                    btnDiscover.Content = "Discover";
                    btnDiscover.IsEnabled = true;
                }
                if (added == 0) await Dialogs.MessageAsync(this, DiscoveryMessage(0), _scale);
            };
            btnAdd.Click += async (_, _) =>
            {
                btnAdd.IsEnabled = false;
                try
                {
                    if (!await _owner.AddDeviceAsync(this)) return;
                }
                finally { btnAdd.IsEnabled = true; }
                LoadFromOwner();
                _ = _eq.RefreshEqAsync();
                _ = RefreshMultiroomAsync();
            };
            var page = Page("Devices", _lblDeviceCount, [LanguageButton(), LayoutButton(), AppFullScreenButton(), IdleBigPlayerButton(), GroupsButton(_devicesGroupMenuLabel, () => GroupMenuText(_owner._deviceIp)), btnDiscover, btnAdd], BuildDevicesBody(), scroll: false);
            page.PropertyChanged += (_, e) =>
            {
                if (e.Property == IsVisibleProperty && page.IsVisible) _ = RefreshDashboardPresetsAsync();
            };
            return page;
        }

        private readonly TextBlock _devicesGroupMenuLabel = new() { MaxWidth = 200, TextTrimming = TextTrimming.CharacterEllipsis };

        private string? GroupNameOf(string ip)
        {
            if (_multiroom == null) return null;
            string leader = TargetOf(ip);
            if (ActiveSavedGroup(_multiroom, leader) is { } group) return group.Name;
            return _multiroom.MemberCount(leader) + _multiroom.OthersOf(leader).Count > 0 ? "Unsaved group" : null;
        }

        private string GroupMenuText(string? ip)
        {
            if (string.IsNullOrEmpty(ip) || _multiroom == null) return "Group";
            return GroupNameOf(ip) ?? "No group";
        }

        private void UpdateDevicesGroupMenuLabel()
        {
            if (_devicesGroupMenuLabel.Text != Loc.T("Switching…")) _devicesGroupMenuLabel.Text = GroupMenuText(_owner._deviceIp);
        }

        private Button LanguageButton()
        {
            var label = Loc.Keep(new TextBlock { Text = Loc.NameOf(Loc.Current), VerticalAlignment = VerticalAlignment.Center });
            var button = new Button
            {
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 6,
                    Children =
                    {
                        new PathIcon { Data = Icons.Language, Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center },
                        label,
                        new PathIcon { Data = Icons.ChevronDown, Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center }
                    }
                }
            };
            button.Classes.Add("pill");
            ToolTip.SetTip(button, "Language");
            button.Click += (_, _) => ShowDropdown(button, Loc.Languages.Select(language => DropdownAction(language.Name, () =>
            {
                _owner.SetLanguage(language.Code);
                return Task.CompletedTask;
            }, language.Code == Loc.Current)).ToList());
            return button;
        }

        private Button GroupsButton(TextBlock label, Func<string> text)
        {
            label.Text = text();
            var button = new Button
            {
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 6,
                    Children = { label, new PathIcon { Data = Icons.ChevronDown, Width = 12, Height = 12 } }
                }
            };
            button.Classes.Add("pill");
            ToolTip.SetTip(button, "Switch on groups");
            button.Click += async (_, _) => await ShowGroupsMenuAsync(button, label, text);
            return button;
        }

        private async Task ShowGroupsMenuAsync(Button button, TextBlock label, Func<string> text)
        {
            var choices = await LoadGroupChoicesAsync(button, label, text);
            if (choices.Count == 0) choices.Add(NoSavedGroupsChoice());
            ShowDropdown(button, choices);
        }

        private static DropdownChoice NoSavedGroupsChoice() => new("There are no saved groups yet", false, false, () => Task.CompletedTask);

        private async Task<List<DropdownChoice>> LoadGroupChoicesAsync(Button button, TextBlock label, Func<string> text)
        {
            button.IsEnabled = false;
            var savedGroups = _owner.GetSavedGroupsAsync();
            var snapshot = await _owner.GetMultiroomSnapshotAsync();
            _savedGroups = await savedGroups;
            _multiroom = snapshot;
            button.IsEnabled = true;
            label.Text = text();

            var active = _savedGroups.Where(saved => ActiveSavedGroup(snapshot, saved.LeaderIp)?.Id == saved.Id).ToList();
            return _savedGroups.Select(group => new DropdownChoice(group.Name, active.Contains(group), snapshot.Online.Contains(group.LeaderIp), async () =>
            {
                bool on = active.Contains(group);
                button.IsEnabled = false;
                label.Text = "Switching…";
                try { await ChangeGroupAsync(() => on ? _owner.SwitchOffSavedGroupAsync(group) : _owner.SwitchOnSavedGroupAsync(group)); }
                finally
                {
                    label.Text = text();
                    button.IsEnabled = true;
                }
                if (!on) ShowDeviceCard(group.LeaderIp);
            })).ToList();
        }

        private static readonly TimeSpan CardFlashTime = TimeSpan.FromSeconds(1.6);

        private void ShowDeviceCard(string ip) => Dispatcher.UIThread.Post(() =>
        {
            if (!_deviceCards.TryGetValue(ip, out var entry) || !entry.Slot.IsEffectivelyVisible) return;
            entry.Slot.BringIntoView();
            if (entry.Card is not Border card) return;
            var before = (card.BorderBrush, card.BorderThickness);
            card.BorderBrush = Palette.Accent;
            card.BorderThickness = new Thickness(2);
            DispatcherTimer.RunOnce(() => (card.BorderBrush, card.BorderThickness) = before, CardFlashTime);
        }, DispatcherPriority.Loaded);

        internal void OnFirmwareChecked() => Dispatcher.UIThread.Post(() =>
        {
            RebuildDeviceCards();
            _ = RefreshDeviceStatusesAsync();
        });

        private async Task RenameDeviceAsync(KnownDevice device)
        {
            if (!_owner.AbilitiesOf(device.Ip).RenameOnDevice) return;
            string? name = await Dialogs.PromptAsync(this,
                $"New name for {device.Name}. The device keeps it, so the WiiM Home app, AirPlay and other apps show it too:", device.Name, _scale);
            name = name?.Trim();
            if (string.IsNullOrEmpty(name) || name == device.Name) return;
            if (name.Length > MaxDeviceNameLength)
            {
                await Dialogs.MessageAsync(this, $"Please use at most {MaxDeviceNameLength} characters.", _scale);
                return;
            }
            if (!await _owner.RenameDeviceAsync(device.Ip, name))
            {
                await Dialogs.MessageAsync(this, $"{device.Name} didn't accept the new name. Check that it's switched on and reachable.", _scale);
                return;
            }
            LoadFromOwner();
            _ = RefreshDeviceStatusesAsync();
            _ = RefreshMultiroomAsync();
        }

        private sealed record CachedCard(string Key, Panel Slot, Control? Members);

        private readonly List<(string Ip, CachedCard Card)> _cachedCards = [];
        private Grid? _compactGrid;

        private string CardKey(KnownDevice d, int position, int count)
        {
            var members = GroupMembers(d.Ip);
            var memberText = string.Join(",", members.Select(ip => $"{ip}:{MemberName(ip)}:{_owner.IsDeviceLocked(ip)}"));
            return $"{_owner.DeviceLayout}|{d.Name}|{_owner.ModelOf(d.Ip)}|{d.Ip == _owner._deviceIp}|{members.Contains(_owner._deviceIp)}|" +
                $"{_owner.FirmwareUpdateFor(d.Ip)?.Summary}|{GroupDescription(d.Ip)?.Text}|{position == 0}|{position == count - 1}|{count > 1}|{memberText}|" +
                $"{_owner.AbilitiesOf(d.Ip)}|{_owner.OrphanSubMaster(d.Ip)}|{(_owner.OrphanSubMaster(d.Ip) is { } master ? _owner.DeviceNameOfId(master) : null)}";
        }

        private void RebuildDeviceCards()
        {
            if (_deviceDrag != null)
            {
                _rebuildAfterDrag = true;
                return;
            }
            UpdateDevicesGroupMenuLabel();
            UpdatePlayerBar();
            _positions.Clear();
            var devices = _owner.AllDevices;
            var cards = new List<(string Ip, CachedCard Card)>();
            bool dashboard = _owner.DeviceLayout == DeviceLayout.Dashboard;
            if (!dashboard) ForgetDashboard();
            for (int position = 0; position < devices.Count && !dashboard; position++)
            {
                var d = devices[position];
                if (IsFollower(d.Ip)) continue;
                string key = CardKey(d, position, devices.Count);
                var card = _cachedCards.FirstOrDefault(c => c.Ip == d.Ip).Card;
                if (card?.Key != key)
                {
                    var members = GroupMembers(d.Ip);
                    var slot = CardSlot(d.Ip, _owner.OrphanSubMaster(d.Ip) is { } master ? OrphanSubCard(d, master)
                        : _owner.CompactDevices ? CompactDeviceCard(d) : SlimRows ? SlimRowCard(d) : DeviceCard(d, position, _owner._knownDevices.Count));
                    card = new CachedCard(key, slot, !_owner.CompactDevices && !SlimRows && members.Count > 1 ? BuildGroupMembersCard(members) : null);
                    if (card.Members != null && slot.Children.FirstOrDefault() is Border deviceCard)
                    {
                        deviceCard.Classes.Add("joinedTop");
                        card.Members.Classes.Add("joinedBottom");
                    }
                }
                cards.Add((d.Ip, card));
            }
            foreach (var (_, old) in _cachedCards)
                if (!cards.Any(c => c.Card == old)) ForgetCard(old);
            _cachedCards.Clear();
            _cachedCards.AddRange(cards);

            var rows = new List<Control>();
            _deviceList.MaxWidth = double.PositiveInfinity;
            if (dashboard)
            {
                _compactGrid = null;
                _wideGrid = null;
                ShowDashboard(rows);
            }
            else if (_owner.CompactDevices && cards.Count > 0)
            {
                _wideGrid = null;
                rows.Add(CompactDeviceGrid([.. cards.Select(c => c.Card.Slot)]));
            }
            else
            {
                _compactGrid = null;
                var units = cards.Select(c => (c.Ip, Parts: c.Card.Members is { } members ? new List<Control> { c.Card.Slot, members } : [c.Card.Slot])).ToList();
                if (_wideDevices && units.Count > 1 && !SlimRows) rows.Add(WideDeviceGrid(units));
                else
                {
                    _wideGrid = null;
                    if (_wideDevices && !SlimRows) _deviceList.MaxWidth = SingleCardMaxWidth;
                    foreach (var part in units.SelectMany(u => u.Parts))
                    {
                        if (part.Parent is Panel parent && parent != _deviceList) parent.Children.Remove(part);
                        rows.Add(part);
                    }
                }
            }
            if (rows.Count == 0) rows.Add(Muted("No devices yet. Use Discover or Add Device."));
            if (!_deviceList.Children.SequenceEqual(rows)) SetRows(_deviceList, rows);

            int n = devices.Count;
            _lblDeviceCount.Text = $"{n} device{(n == 1 ? "" : "s")}";
            foreach (var ip in _volumeControls.Keys) ApplyVolume(ip);
            foreach (var ip in _nowPlayingControls.Keys) ApplyNowPlaying(ip);
            foreach (var ip in _channelButtons.Keys) ApplyChannel(ip);
        }

        private void ForgetCard(CachedCard card)
        {
            bool Inside(Control control) => control.GetSelfAndLogicalAncestors().Any(a => a == card.Slot || a == card.Members);
            Forget(_volumeControls, v => Inside(v.Slider));
            Forget(_groupVolumes, g => Inside(g.Controls.Slider));
            Forget(_nowPlayingControls, c => Inside(c.Art));
            Forget(_inputLabels, Inside);
            Forget(_channelButtons, Inside);
            Forget(_deviceCards, c => Inside(c.Slot));
            Forget(_cardTints, t => Inside(t.Card));
            Forget(_powerButtons, p => Inside(p.Button));
        }

        private static void Forget<T>(Dictionary<string, T> entries, Func<T, bool> inside)
        {
            foreach (var key in entries.Where(e => inside(e.Value)).Select(e => e.Key).ToList()) entries.Remove(key);
        }

        private Border DeviceCard(KnownDevice d, int position, int count)
        {
            var members = GroupMembers(d.Ip);
            bool active = d.Ip == _owner._deviceIp;
            bool locked = _owner.IsDeviceLocked(d.Ip);
            var abilities = _owner.AbilitiesOf(d.Ip);

            var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            title.Children.Add(new TextBlock { Text = d.Name, Classes = { "device" } });
            if (_owner.ModelOf(d.Ip) is { Length: > 0 } model)
                title.Children.Add(new TextBlock { Text = model, Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center });
            if (active)
                title.Children.Add(new TextBlock { Text = "●  Active", Classes = { "accent" }, VerticalAlignment = VerticalAlignment.Center });
            if (_owner.FirmwareUpdateFor(d.Ip) is { } update)
            {
                var badge = new TextBlock { Text = "⬆  Update available", Classes = { "accent" }, VerticalAlignment = VerticalAlignment.Center };
                ToolTip.SetTip(badge, $"{update.Summary}. {FirmwareUpdateAdvice}");
                title.Children.Add(badge);
            }
            var info = new StackPanel();
            info.Children.Add(title);
            if (GroupDescription(d.Ip) is { } group)
                info.Children.Add(new TextBlock { Text = group.Text, Foreground = group.Brush, Margin = new Thickness(0, 4, 0, 0) });

            var actions = new WrapPanel
            {
                ItemSpacing = 4, LineSpacing = 8, ItemsAlignment = WrapPanelItemsAlignment.End, VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 0, 0, 0)
            };
            if (abilities.Inputs || HasSourceButton(d.Ip))
            {
                var input = InputButton(d.Ip);
                input.IsEnabled = !locked;
                actions.Children.Add(input);
            }
            var (bigPlayer, _) = IconPill(Icons.FullScreen, "Open the big player");
            bigPlayer.Classes.Add("flat");
            bigPlayer.Click += (_, _) => ShowNowPlayingView(d.Ip);
            actions.Children.Add(bigPlayer);
            var (link, linkIcon) = IconPill(Icons.Link, null);
            link.Classes.Add("flat");
            HookLinkButton(link, linkIcon, d.Ip);
            link.IsEnabled = !locked;
            link.IsVisible = abilities.Grouping;
            var corner = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -2, 0, 0)
            };
            if (abilities.Power) corner.Children.Add(PowerButton(d.Ip, 18, 34));
            corner.Children.Add(link);
            corner.Children.Add(DeviceSettingsButton(d.Ip));
            actions.Children.Add(LockButton(d.Ip, 18));
            var (more, _) = IconPill(Icons.More, "More for this device");
            more.Classes.Add("flat");
            more.Click += async (_, _) =>
            {
                var choices = DeviceMenu(d, active, locked);
                choices.InsertRange(0, await SoundModeChoicesAsync(d.Ip, locked));
                ShowDropdown(more, choices);
            };
            actions.Children.Add(more);

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto") };
            grid.Children.Add(info);
            Grid.SetColumn(actions, 1);
            grid.Children.Add(actions);
            var nowPlayingRow = BuildNowPlayingRow(d.Ip);
            if (locked && _nowPlayingControls.TryGetValue(d.Ip, out var playback))
            {
                if (playback.PlayPause.Parent is Control transport) transport.IsEnabled = false;
                playback.PositionRow.IsEnabled = false;
            }
            Grid.SetRow(nowPlayingRow, 1);
            Grid.SetColumnSpan(nowPlayingRow, 2);
            grid.Children.Add(nowPlayingRow);
            Grid.SetRow(corner, 1);
            Grid.SetColumn(corner, 1);
            grid.Children.Add(corner);
            var volumeRow = members.Count > 1 ? BuildGroupVolumeRow(d.Ip, members) : BuildVolumeRow(d.Ip);
            if (members.Count == 1) volumeRow.IsEnabled = !locked;
            nowPlayingRow.RowDefinitions = new RowDefinitions("Auto,Auto");
            Grid.SetRow(volumeRow, 1);
            Grid.SetColumn(volumeRow, 1);
            nowPlayingRow.Children.Add(volumeRow);
            if (_nowPlayingControls.TryGetValue(d.Ip, out var cover))
            {
                cover.Art.Width = cover.Art.Height = CardWideArtSize;
                cover.Art.VerticalAlignment = VerticalAlignment.Top;
                nowPlayingRow.Margin = new Thickness(0, 4, 0, 0);
                int artIndex = nowPlayingRow.Children.IndexOf(cover.Art);
                nowPlayingRow.Children.Remove(cover.Art);
                var artHolder = new Canvas
                {
                    Width = CardWideArtSize + cover.Art.Margin.Left + cover.Art.Margin.Right, Height = 0, VerticalAlignment = VerticalAlignment.Top,
                    Children = { cover.Art }
                };
                Grid.SetRowSpan(artHolder, 2);
                nowPlayingRow.Children.Insert(Math.Max(0, artIndex), artHolder);
                if (cover.PlayPause.Parent is StackPanel transportButtons)
                {
                    nowPlayingRow.Children.Remove(transportButtons);
                    volumeRow.Margin = new Thickness(0);
                    volumeRow.VerticalAlignment = VerticalAlignment.Center;
                    var transportColumn = new ColumnDefinition(GridLength.Auto);
                    volumeRow.ColumnDefinitions.Add(transportColumn);
                    Grid.SetColumn(transportButtons, volumeRow.ColumnDefinitions.Count - 1);
                    Grid.SetRow(transportButtons, 0);
                    transportButtons.VerticalAlignment = VerticalAlignment.Center;
                    transportButtons.HorizontalAlignment = HorizontalAlignment.Right;
                    transportButtons.Margin = new Thickness(14, 0, -8, 0);
                    volumeRow.Children.Add(transportButtons);
                    cover.PlayPause.SizeChanged += (_, e) => transportColumn.MinWidth =
                        e.NewSize.Width * TransportButtonCount + transportButtons.Spacing * (TransportButtonCount - 1) + transportButtons.Margin.Left + transportButtons.Margin.Right;
                    AlignSeekWithVolume(cover.PositionRow, cover.Position, volumeRow);
                }
                StyleCardTexts(d.Ip, cover);
            }

            var card = new Border { Child = grid };
            card.Classes.Add("card");
            if (active) card.Classes.Add("active");
            MakeCardSelectable(card, d, active, locked);
            if (_nowPlayingControls.TryGetValue(d.Ip, out var shown)) TintCardFromArt(d.Ip, card, shown.Art);
            return card;
        }

        private Border OrphanSubCard(KnownDevice d, string masterUuid)
        {
            bool active = d.Ip == _owner._deviceIp;
            bool locked = _owner.IsDeviceLocked(d.Ip);
            string? masterName = _owner.DeviceNameOfId(masterUuid);

            var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            title.Children.Add(new TextBlock { Text = d.Name, Classes = { "device" } });
            if (_owner.ModelOf(d.Ip) is { Length: > 0 } model)
                title.Children.Add(new TextBlock { Text = model, Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center });
            if (active)
                title.Children.Add(new TextBlock { Text = "●  Active", Classes = { "accent" }, VerticalAlignment = VerticalAlignment.Center });
            var message = new TextBlock
            {
                Text = masterName != null
                    ? $"Unable to connect to {masterName}, the device this subwoofer is paired with. Make sure it's switched on and connected."
                    : "Unable to connect to the paired device. Make sure it's switched on and connected.",
                TextWrapping = TextWrapping.Wrap, Classes = { "muted" }, Margin = new Thickness(0, 6, 0, 0)
            };
            var pair = Pill(masterName != null ? "Pair again" : "Pair now", accent: true);
            ToolTip.SetTip(pair, "Pair this subwoofer with one of your devices that's switched on");
            pair.HorizontalAlignment = HorizontalAlignment.Left;
            pair.Margin = new Thickness(0, 10, 0, 0);
            pair.IsEnabled = !locked;
            pair.Click += async (_, _) => await PairOrphanSubAsync(d, masterName, pair);

            var (more, _) = IconPill(Icons.More, "More for this device");
            more.Classes.Add("flat");
            more.VerticalAlignment = VerticalAlignment.Top;
            more.Click += (_, _) => ShowDropdown(more, DeviceMenu(d, active, locked));

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            grid.Children.Add(new StackPanel { Children = { title, message, pair } });
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Top, Children = { DeviceSettingsButton(d.Ip), more } };
            Grid.SetColumn(tools, 1);
            grid.Children.Add(tools);
            var card = new Border { Child = grid };
            card.Classes.Add("card");
            if (_owner.CompactDevices && _owner.DeviceLayout != DeviceLayout.Dashboard)
            {
                card.Margin = new Thickness(0, 0, CompactGap, CompactGap);
                card.Padding = new Thickness(16, 12);
            }
            if (active) card.Classes.Add("active");
            MakeCardSelectable(card, d, active, locked);
            return card;
        }

        private async Task PairOrphanSubAsync(KnownDevice sub, string? masterName, Button button)
        {
            button.IsEnabled = false;
            try
            {
                var hosts = await _owner.FindSubHostsAsync(sub.Ip);
                if (hosts.Count == 0)
                {
                    await Dialogs.MessageAsync(this, masterName != null
                        ? $"None of your devices that can use a WiiM Sub answer right now. Switch {masterName} on, then try again."
                        : "None of your devices that can use a WiiM Sub answer right now. Switch on the device the subwoofer was paired with, then try again.",
                        _scale);
                    return;
                }
                var combo = new FitComboBox();
                foreach (var host in hosts) combo.Items.Add(ComboItem(host, host.Device.Name));
                combo.SelectedIndex = Math.Max(0, hosts.FindIndex(h => h.Device.Name == masterName));
                var wired = new RadioButton
                {
                    GroupName = "OrphanSubConnection",
                    Content = new TextBlock { Text = "Wired (recommended): connect an RCA cable from this device's SUB OUT to the Sub Pro", TextWrapping = TextWrapping.Wrap, MaxWidth = 330 }
                };
                var wireless = new RadioButton
                {
                    GroupName = "OrphanSubConnection",
                    Content = new TextBlock { Text = "Wireless over Wi-Fi", TextWrapping = TextWrapping.Wrap, MaxWidth = 330 }
                };
                void ShowConnection()
                {
                    bool canWire = (combo.SelectedItem as ComboBoxItem)?.Tag is SubHost { Wired: true };
                    wired.IsVisible = canWire;
                    wired.IsChecked = canWire;
                    wireless.IsChecked = !canWire;
                }
                combo.SelectionChanged += (_, _) => ShowConnection();
                ShowConnection();
                var content = new StackPanel
                {
                    Spacing = 10,
                    Children =
                    {
                        new TextBlock { Text = "WiiM subwoofer", Classes = { "heading" } },
                        new TextBlock { Text = $"Choose the device to connect {sub.Name} to.", TextWrapping = TextWrapping.Wrap, MaxWidth = 360, Classes = { "muted" } },
                        ShareField("Device", combo),
                        ShareField("Connection", new StackPanel { Spacing = 6, Children = { wired, wireless } })
                    }
                };
                if (!await Dialogs.ChooseAsync(this, content, "Connect", _scale)) return;
                if ((combo.SelectedItem as ComboBoxItem)?.Tag is not SubHost chosen) return;
                bool useWire = wired.IsChecked == true && chosen.Wired;
                object? label = button.Content;
                button.Content = "Pairing…";
                bool ok = await _owner.PairOrphanSubAsync(sub, chosen.Device.Ip, useWire);
                button.Content = label;
                await Dialogs.MessageAsync(this, ok
                    ? $"{sub.Name} is connected to {chosen.Device.Name}." + (useWire ? " Make sure the RCA cable goes from the SUB OUT to the Sub Pro." : string.Empty)
                    : $"Couldn't connect {sub.Name} to {chosen.Device.Name}. Restart both devices, then try again.", _scale);
            }
            finally { button.IsEnabled = true; }
        }

        private List<DropdownChoice> DeviceMenu(KnownDevice d, bool active, bool locked)
        {
            var choices = new List<DropdownChoice>
            {
                DropdownAction("Open the big player in its own window", () => { ShowNowPlayingWindow(d.Ip); return Task.CompletedTask; }),
                DropdownAction("Open or close the mini player", () => { _owner.ToggleMiniPlayer(d.Ip); return Task.CompletedTask; })
            };
            choices.AddRange(SettingChoices(d.Ip));
            choices.Add(new DropdownChoice("Remove from the list…", false, !locked, async () =>
            {
                if (!await Dialogs.ConfirmAsync(this,
                        $"Remove {d.Name} from Wiim Control? The device itself isn't changed, and you can add it again with Discover or Add Device.",
                        _scale)) return;
                _owner.RemoveDevice(d);
                ReloadSoon(refreshEq: active);
            }));
            return choices;
        }

        private static void ReserveLine(StackPanel lines, Control line, Func<double> height)
        {
            int index = lines.Children.IndexOf(line);
            if (index < 0) return;
            lines.Children.RemoveAt(index);
            var slot = new Panel { Children = { line } };
            slot.Loaded += (_, _) => slot.MinHeight = height();
            lines.Children.Insert(index, slot);
        }

        private static double LineHeight(TextBlock text)
        {
            var probe = new TextBlock { Text = "Ag", FontSize = text.FontSize, FontFamily = text.FontFamily, FontWeight = text.FontWeight };
            probe.Measure(Size.Infinity);
            return probe.DesiredSize.Height;
        }

        private void StyleCardTexts(string ip, NowPlayingControls cover)
        {
            foreach (var time in new[] { cover.Elapsed, cover.Total }) time.Foreground = Palette.Text;
            cover.Detail.Classes.Remove("dim");
            cover.Detail.Classes.Add("muted");
            cover.Elapsed.TextAlignment = TextAlignment.Center;
            cover.Position.Margin = new Thickness(6, 0, 12, 0);
            if (cover.PositionRow.Parent is StackPanel lines)
            {
                ReserveLine(lines, cover.Artist, () => LineHeight(cover.Artist) + cover.Artist.Margin.Top + cover.Artist.Margin.Bottom);
                if (cover.Detail.Parent is Control detailRow)
                    ReserveLine(lines, detailRow, () => Math.Max(LineHeight(cover.Detail), cover.Playing.Height) + detailRow.Margin.Top + detailRow.Margin.Bottom);
                ReserveLine(lines, cover.PositionRow, () => cover.Position.Height + cover.PositionRow.Margin.Top + cover.PositionRow.Margin.Bottom);
            }
            if (!_volumeControls.TryGetValue(ip, out var volume)) return;
            if (volume.Mute.Parent is Grid volumeRow)
            {
                var seekLead = cover.PositionRow.ColumnDefinitions[0];
                var volumeLead = volumeRow.ColumnDefinitions[0];
                volume.Mute.HorizontalAlignment = HorizontalAlignment.Center;
                double room = 0;
                cover.PositionRow.Loaded += (_, _) => room = TimeRoom.Widest("-0:00:00", cover.Elapsed);
                cover.PositionRow.LayoutUpdated += (_, _) =>
                {
                    double lead = Math.Max(room, Math.Max(volume.Mute.DesiredSize.Width, cover.Elapsed.DesiredSize.Width));
                    if (Math.Abs(seekLead.MinWidth - lead) > 0.5) seekLead.MinWidth = lead;
                    if (Math.Abs(volumeLead.MinWidth - lead) > 0.5) volumeLead.MinWidth = lead;
                };
            }
            volume.Value.TextAlignment = TextAlignment.Right;
        }

        private const double InputButtonWidth = 140;

        private Button InputButton(string ip)
        {
            var label = new TextBlock { Text = "Input", VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var chevron = new PathIcon { Data = Icons.ChevronDown, Width = 12, Height = 12, Margin = new Thickness(6, 0, 0, 0) };
            DockPanel.SetDock(chevron, Dock.Right);
            var button = new Button
            {
                MaxWidth = InputButtonWidth, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = new DockPanel { Children = { chevron, label } }
            };
            button.Classes.Add("pill");
            button.Classes.Add("flat");
            ToolTip.SetTip(button, "Choose the device's input");
            button.Click += async (_, _) => await ShowInputMenuAsync(ip, button);
            _inputLabels[ip] = label;
            return button;
        }

        private async Task ShowInputMenuAsync(string ip, Button button)
        {
            if (await ShowDenonInputMenuAsync(ip, button)) return;
            if (_owner.IsOtherDevice(ip))
            {
                bool sending = PcAudioSupported && _owner.IsPlayingPcAudio(ip);
                if (PcAudioSupported)
                    ShowDropdown(button, StreamChoices(ip, sending));
                return;
            }
            button.IsEnabled = false;
            var inputs = await _owner.GetInputsAsync(ip);
            button.IsEnabled = true;
            if (inputs == null)
            {
                await Dialogs.MessageAsync(this, "Couldn't get the inputs from the device. Check that it's switched on and reachable.", _scale);
                return;
            }
            bool streaming = PcAudioSupported && _owner.IsPlayingPcAudio(ip);
            string? current = !streaming && _statuses.TryGetValue(ip, out var status) ? InputOfMode(status.Mode) : null;
            var choices = inputs.Select(input => new DropdownChoice(_owner.InputName(ip, input), IsSameInput(input, current), true, async () =>
            {
                if (streaming) await _owner.SetPcAudioAsync(ip, false);
                await SwitchInputAsync(ip, input);
            })).ToList();
            if (PcAudioSupported)
                choices.AddRange(StreamChoices(ip, streaming));
            ShowDropdown(button, choices);
        }

        private Task SetPcAudioAsync(string ip, bool on) => ShowPcAudioResultAsync(_owner.SetPcAudioAsync(ip, on), on);

        private async Task ShowPcAudioResultAsync(Task<bool> starting, bool on)
        {
            if (!await starting && on)
            {
                await Dialogs.MessageAsync(this, "The device didn't start playing this computer's sound. Check that it's switched on and reachable.", _scale);
                return;
            }
            await Task.Delay(1500);
            await RefreshDeviceStatusesAsync();
        }

        internal void OnPcAudioChanged()
        {
            foreach (var ip in _inputLabels.Keys.ToList()) ApplyNowPlaying(ip);
        }

        private static (Button Button, PathIcon Icon) IconPill(StreamGeometry geometry, string? tip)
        {
            var icon = new PathIcon { Data = geometry, Width = 18, Height = 18 };
            var button = new Button
            {
                Content = new Grid { Children = { new TextBlock { Text = " ", Opacity = 0 }, icon } },
                Padding = new Thickness(14, 8), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
            };
            button.Classes.Add("pill");
            if (tip != null) ToolTip.SetTip(button, tip);
            return (button, icon);
        }

        private async Task SwitchInputAsync(string ip, string input)
        {
            _owner.OnInputChosen(ip);
            if (!await _owner.SwitchInputAsync(ip, input))
            {
                await Dialogs.MessageAsync(this, "The device didn't switch the input. Check that it's switched on and reachable.", _scale);
                return;
            }
            if (_inputLabels.TryGetValue(ip, out var label)) label.Text = _owner.InputName(ip, input);
            await Task.Delay(1500);
            await RefreshDeviceStatusesAsync();
            if (ip == _eq.EqIp && _eq.EqInputChoice == null) await _eq.RefreshEqAsync();
            if (input.Equals("HDMI", StringComparison.OrdinalIgnoreCase)) await CheckHdmiConnectionAsync(ip);
        }

        private async Task CheckHdmiConnectionAsync(string ip)
        {
            await Task.Delay(HdmiCheckDelay);
            if (await _owner.GetInputConnectionsAsync(ip) is not { } connections) return;
            if (connections.FirstOrDefault(c => c.Mode.Equals("HDMI", StringComparison.OrdinalIgnoreCase)) is not { } hdmi) return;
            string arc = _owner.ArcName(ip), device = _owner.DeviceNameOf(ip);
            if (hdmi.Cable == false)
                await Dialogs.MessageAsync(this, Loc.F("{0} has no HDMI cable connected. Connect it to the TV's {1} port.", device, arc), _scale);
            else if (ArcMissing(hdmi))
                await Dialogs.MessageAsync(this, Loc.F("{0} isn't connected to the TV over HDMI {1}.", device, arc) + " " + ArcHelp(arc), _scale);
        }

        private static readonly TimeSpan HdmiCheckDelay = TimeSpan.FromSeconds(2);

        private const double CardArtSize = 92;
        private const double CardWideArtSize = 124;
        private const double CardSmallArtSize = 64;
        private const int TransportButtonCount = 5;
        private const double CardPlaceholderSize = 38;

        private void HookCoverOpen(ArtworkView art, string ip)
        {
            art.Cursor = new Cursor(StandardCursorType.Hand);
            ToolTip.SetTip(art, "Open the big player");
            art.Tapped += (_, e) =>
            {
                e.Handled = true;
                ShowNowPlayingView(ip);
            };
        }

        private Button LockButton(string ip, double iconSize)
        {
            bool locked = _owner.IsDeviceLocked(ip);
            var (button, icon) = IconButton(locked ? Icons.Lock : Icons.LockOpen);
            icon.Width = icon.Height = iconSize;
            if (locked) icon.Foreground = Palette.AccentText;
            ToolTip.SetTip(button, locked
                ? "Locked. Volume, playback and other changes to this device are blocked here. Click to unlock."
                : "Lock this device so its volume, playback and other settings can't be changed here by accident");
            button.Click += (_, _) =>
            {
                _owner.SetDeviceLocked(ip, !locked);
                RebuildDeviceCards();
            };
            return button;
        }

        private ScaledContent ScaledPopup(Control content) => new() { Scale = _scale, Child = content };

        private void FillInputPills(WrapPanel panel, IEnumerable<string> inputs, string? selected, string? playing, Func<string, string> nameOf,
            Func<string, string> tipFor, Func<string, Task> choose)
        {
            panel.Children.Clear();
            foreach (var input in inputs)
            {
                string name = nameOf(input);
                var pill = Pill(input == playing ? $"•  {Loc.T(name)}" : name, accent: input == selected);
                ToolTip.SetTip(pill, input == playing ? Loc.F("{0} is playing now", Loc.T(name)) : tipFor(name));
                pill.Click += async (_, _) => { if (input != selected) await choose(input); };
                panel.Children.Add(pill);
            }
        }

        private static void AlignSeekWithVolume(Control positionRow, Control position, Grid volumeRow)
        {
            void Align()
            {
                if (volumeRow.Children.OfType<LevelSlider>().FirstOrDefault() is not { } volume) return;
                if (positionRow.Bounds.Width <= 0 || volume.Bounds.Width <= 0) return;
                double volumeTail = volumeRow.Bounds.Width - volume.Bounds.Right;
                double seekTail = positionRow.Bounds.Width - position.Bounds.Right;
                double right = Math.Max(0, volumeTail - seekTail);
                var m = positionRow.Margin;
                if (Math.Abs(m.Right - right) > 0.5) positionRow.Margin = new Thickness(m.Left, m.Top, right, m.Bottom);
            }
            positionRow.SizeChanged += (_, _) => Align();
            volumeRow.SizeChanged += (_, _) => Align();
            foreach (var slider in volumeRow.Children.OfType<LevelSlider>()) slider.SizeChanged += (_, _) => Align();
        }

        private Grid BuildNowPlayingRow(string ip)
        {
            var art = new ArtworkView { VerticalAlignment = VerticalAlignment.Center };
            HookCoverOpen(art, ip);
            var title = new ContentText { Classes = { "heading" }, TextTrimming = TextTrimming.CharacterEllipsis };
            var artist = new ContentText { Classes = { "muted" }, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) }.HideWhenEmpty();
            var detail = new TextBlock { Classes = { "dim", "small" }, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var playing = new PlayingIndicator { Foreground = Palette.AccentText, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var detailRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0), Children = { playing, detail } };
            DockPanel.SetDock(playing, Dock.Left);
            var positionRow = BuildPositionRow(ip, out var position, out var elapsed, out var total);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, artist, detailRow, positionRow } };
            art.Width = art.Height = CardArtSize;
            art.PlaceholderSize = CardPlaceholderSize;

            var (shuffle, shuffleIcon) = IconButton(Icons.Shuffle);
            var (repeat, repeatIcon) = IconButton(Icons.Repeat);
            shuffle.IsVisible = repeat.IsVisible = false;
            shuffle.Click += async (_, _) => await ToggleShuffleAsync(ip);
            repeat.Click += async (_, _) => await CycleRepeatAsync(ip);
            var (previous, _) = IconButton(Icons.Previous);
            var (playPause, playPauseIcon) = IconButton(Icons.Play);
            var (next, _) = IconButton(Icons.Next);
            previous.Click += async (_, _) => await TransportAsync(ip, "prev");
            playPause.Click += async (_, _) => await TransportAsync(ip, "onepause");
            next.Click += async (_, _) => await TransportAsync(ip, "next");
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center,
                Children = { shuffle, previous, playPause, next, repeat }
            };
            _nowPlayingControls[ip] = new NowPlayingControls(art, title, artist, detail, playing, playPause, playPauseIcon, previous, next,
                shuffle, shuffleIcon, repeat, repeatIcon, positionRow, position, elapsed, total);

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 14, 0, 0) };
            row.Children.Add(art);
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            Grid.SetColumn(buttons, 2);
            row.Children.Add(buttons);
            bool? under = null;
            void Fit()
            {
                if (row.Bounds.Width <= 0 || art.Parent != row || buttons.Parent != row) return;
                double room = row.Bounds.Width - buttons.DesiredSize.Width - NowPlayingMinTextWidth - art.Margin.Left - art.Margin.Right;
                bool narrow = room < CardSmallArtSize;
                double size = narrow ? CardArtSize : Math.Min(CardArtSize, Math.Floor(room));
                if (Math.Abs(art.Width - size) > 0.5)
                {
                    art.Width = art.Height = size;
                    art.PlaceholderSize = Math.Round(CardPlaceholderSize * size / CardArtSize);
                }
                if (narrow == under) return;
                under = narrow;
                row.RowDefinitions = new RowDefinitions(narrow ? "Auto,Auto" : "Auto");
                Grid.SetRow(buttons, narrow ? 1 : 0);
                Grid.SetColumn(buttons, narrow ? 1 : 2);
                buttons.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
                buttons.Margin = narrow ? new Thickness(NowPlayingButtonsIndent, 6, 0, 0) : new Thickness(0);
                Grid.SetRowSpan(art, narrow ? 2 : 1);
            }
            row.SizeChanged += (_, _) => Fit();
            buttons.SizeChanged += (_, _) => Fit();
            return row;
        }

        private const double NowPlayingMinTextWidth = 200;
        private const double NowPlayingButtonsIndent = -8;

        private void ApplyFollowers()
        {
            foreach (var ip in _nowPlayingControls.Keys.Where(ip => TargetOf(ip) != ip).ToList()) ApplyNowPlaying(ip);
        }

        internal void OnComputerPlaybackChanged() => Dispatcher.UIThread.Post(() =>
        {
            foreach (var ip in _owner.AllDevices.Select(d => d.Ip).Where(_statuses.ContainsKey).ToList()) ApplyNowPlaying(ip);
        });

        private string InputTextOf(string ip) => !_statuses.TryGetValue(ip, out var known) ? "Input"
                : _owner.IsPlayingPcAudio(ip) && IsNetworkMode(known.Mode) ? "This computer"
                : known.InputLabel.Length > 0 ? known.InputLabel
                : _owner.IsOtherDevice(ip) ? "Network"
                : InputOfMode(known.Mode) is { } input ? _owner.InputName(ip, input)
                : SourceName(known.Mode) is { Length: > 0 } name ? name
                : "Input";

        private void ApplyNowPlaying(string ip)
        {
            string inputText = InputTextOf(ip);
            if (_inputLabels.TryGetValue(ip, out var inputLabel)) inputLabel.Text = inputText;
            ApplyPower(ip);
            if (_nowPlayingControls.TryGetValue(ip, out var card)) ApplyNowPlayingTo(ip, card);
            if (_npIp == ip && _npControls != null) ApplyNowPlayingTo(ip, _npControls);
            if (_npIp == ip && _npBarControls != null) ApplyNowPlayingTo(ip, _npBarControls);
            ApplyPlayerBarNowPlaying(ip, inputText);
            ApplyLibraryPlayer(ip);
            ApplyDashboardSource(ip);
            RefreshPlayingPreset(ip);
            if (ip == _owner._deviceIp) UpdateTaskbar();
        }

        private void ApplyNowPlayingTo(string ip, NowPlayingControls c)
        {
            if (!_statuses.TryGetValue(ip, out var status))
            {
                if (ReferenceEquals(c, _npControls)) ForgetHeldText();
                c.Title.Text = Loc.T(_volumes.Count == 0 && _statuses.Count == 0 ? "Loading…" : "Not reachable");
                c.Artist.Text = c.Detail.Text = string.Empty;
                c.Playing.IsVisible = false;
                ShowPositionRow(c, false);
                c.Shuffle.IsVisible = c.Repeat.IsVisible = false;
                c.Previous.IsVisible = c.Next.IsVisible = true;
                _positions.Remove(ip);
                c.PlayPause.IsEnabled = c.Previous.IsEnabled = c.Next.IsEnabled = false;
                c.Art.ImageUrl = string.Empty;
                c.Art.Bitmap = null;
                c.Art.PlaceholderIcon = Icons.Music;
                if (ReferenceEquals(c, _npControls)) SetNowPlayingPlaceholder(Icons.Music, artComing: false);
                return;
            }

            string leaderIp = TargetOf(ip);
            var leaderStatus = leaderIp != ip ? _statuses.GetValueOrDefault(leaderIp) : null;
            bool following = leaderStatus != null;
            if (leaderStatus != null) status = leaderStatus;
            status = _owner.WithOnlineArtwork(_owner.WithComputerPlayback(leaderIp, status));
            string songBefore = ShownSong(c);
            var texts = _owner.NowPlayingTexts(status, leaderIp, following);
            if (!HoldNowPlayingText(c, texts, status.ArtUrl)) (c.Title.Text, c.Artist.Text, c.Detail.Text) = texts;
            bool sameSong = songBefore == $"{texts.Title}\n{texts.Artist}";
            c.Art.PlaceholderIcon = Icons.ForInput(InputOfMode(status.Mode));
            if (ReferenceEquals(c, _npControls)) SetNowPlayingPlaceholder(c.Art.PlaceholderIcon, status.ArtUrl.Length > 0 || _owner.OnlineArtworkSearching);
            Icons.SetPlayPause(c.PlayPauseIcon, status.IsPlaying);
            c.Playing.IsVisible = status.IsPlaying;
            c.PlayPause.IsEnabled = c.Previous.IsEnabled = c.Next.IsEnabled = true;
            ApplyPlayback(ip, c, status);
            if (ReferenceEquals(c, _npControls))
            {
                CheckVuStyle();
                UpdateLyricsTrack(status);
                UpdatePolaroidTrack(ip, status);
                UpdatePixelTrack(status);
                UpdateNixieTrack(status);
                UpdateCoverflowTrack(leaderIp, status);
                UpdateQueueTrack(status);
                UpdateStationLogo(status);
                UpdateGatefoldTrack(status);
                UpdateAlbumDetailsTrack(status);
                _npArtworkNotice.IsVisible = _owner.ArtworkLookupLimited(status);
            }
            bool deviceCopy = sameSong && c.Art.ImageUrl.Length > 0 && !IsOnDevice(c.Art.ImageUrl, leaderIp) && IsOnDevice(status.ArtUrl, leaderIp);
            if (status.ArtUrl != c.Art.ImageUrl && !deviceCopy)
            {
                c.Art.ImageUrl = status.ArtUrl;
                c.Art.Bitmap = null;
                if (status.ArtUrl.Length > 0) _ = LoadArtworkAsync(c.Art, status.ArtUrl);
            }
        }

        private static bool IsOnDevice(string url, string ip) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.Equals(ip, StringComparison.OrdinalIgnoreCase);

        internal bool IsShowingArtwork(Avalonia.Media.Imaging.Bitmap bitmap) =>
            _nowPlayingControls.Values.Any(c => c.Art.Shows(bitmap)) ||
            (_npControls != null && ReferenceEquals(_npControls.Art.Bitmap, bitmap)) ||
            (_npBarControls != null && ReferenceEquals(_npBarControls.Art.Bitmap, bitmap)) ||
            (_barControls != null && ReferenceEquals(_barControls.Art.Bitmap, bitmap)) ||
            (_libraryPlayerControls != null && ReferenceEquals(_libraryPlayerControls.Art.Bitmap, bitmap)) ||
            ReferenceEquals(_npCover.Source, bitmap) || ReferenceEquals(_npCoverOld.Source, bitmap) || ReferenceEquals(_npPendingArt, bitmap) ||
            IsCardBlur(bitmap) || IsFlowShowing(bitmap) ||
            _presets.ShowsImage(bitmap);

        private async Task LoadArtworkAsync(ArtworkView view, string url)
        {
            var image = await _owner.GetArtworkAsync(url);
            if (view.ImageUrl == url) view.Bitmap = image;
        }

        private async Task TransportAsync(string ip, string action)
        {
            await _owner.SendTransportAsync(TargetOf(ip), action);
            await Task.Delay(600);
            if (IsVisible) await RefreshDeviceStatusesAsync();
        }
    }
}
