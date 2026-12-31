using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double SlimRowHeight = 60;
        private const double SlimArtSize = 52;
        private const double SlimNameWidth = 190;
        private const double SlimSliderMinWidth = 60;
        private const double SlimPlaySize = 38;

        private const double SlimTimeWidth = 46;

        private bool SlimRows => _owner.DeviceLayout == DeviceLayout.Rows;

        private sealed class SharedWidth
        {
            private readonly List<Border> _holders = [];
            private double _width;

            public Border Hold(Control content, HorizontalAlignment alignment)
            {
                content.HorizontalAlignment = alignment;
                var holder = new Border { Child = content, MinWidth = _width, VerticalAlignment = VerticalAlignment.Center };
                _holders.Add(holder);
                content.SizeChanged += (_, e) =>
                {
                    if (e.NewSize.Width <= _width + 0.5) return;
                    _width = e.NewSize.Width;
                    _holders.RemoveAll(h => !h.IsAttachedToVisualTree() && h != holder);
                    foreach (var h in _holders) h.MinWidth = _width;
                };
                return holder;
            }
        }

        private readonly SharedWidth _slimTransportWidth = new();
        private readonly SharedWidth _slimActionsWidth = new();

        private Border SlimRowCard(KnownDevice d)
        {
            var members = GroupMembers(d.Ip);
            bool active = d.Ip == _owner._deviceIp;
            bool locked = _owner.IsDeviceLocked(d.Ip);
            var abilities = _owner.AbilitiesOf(d.Ip);

            var art = new ArtworkView
            {
                Width = SlimArtSize, Height = SlimArtSize, PlaceholderSize = 22, Margin = new Thickness(0), CornerRadius = new CornerRadius(6),
                VerticalAlignment = VerticalAlignment.Center
            };
            HookCoverOpen(art, d.Ip);

            var name = new TextBlock
            {
                Text = members.Count > 1 ? $"{d.Name} +{members.Count - 1}" : d.Name, FontSize = 15, FontWeight = FontWeight.Bold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var nameLine = new DockPanel();
            if (active)
            {
                var dot = new TextBlock { Text = "●", Classes = { "accent" }, FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
                ToolTip.SetTip(dot, "Active device");
                DockPanel.SetDock(dot, Dock.Left);
                nameLine.Children.Add(dot);
            }
            nameLine.Children.Add(name);
            var playing = new PlayingIndicator { Foreground = Palette.AccentText, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            DockPanel.SetDock(playing, Dock.Left);
            var detail = new TextBlock { Classes = { "muted", "small" }, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var who = new StackPanel
            {
                Width = SlimNameWidth, VerticalAlignment = VerticalAlignment.Center, Spacing = 3,
                Children = { nameLine, new DockPanel { Children = { playing, detail } } }
            };

            var title = new ContentText { FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var artist = new ContentText { Classes = { "muted" }, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) }
                .HideWhenEmpty();
            var titleLine = new DockPanel();
            DockPanel.SetDock(title, Dock.Left);
            title.MaxWidth = 420;
            titleLine.Children.Add(title);
            titleLine.Children.Add(artist);
            var positionRow = BuildPositionRow(d.Ip, out var position, out var elapsed, out var total);
            positionRow.Margin = new Thickness(0, 2, 0, 0);
            elapsed.MinWidth = total.MinWidth = SlimTimeWidth;
            elapsed.TextAlignment = TextAlignment.Right;
            position.MinWidth = SlimSliderMinWidth;
            var song = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto"), VerticalAlignment = VerticalAlignment.Center, Children = { titleLine } };
            Grid.SetRow(positionRow, 1);
            song.Children.Add(positionRow);

            var (shuffle, shuffleIcon) = IconButton(Icons.Shuffle);
            var (repeat, repeatIcon) = IconButton(Icons.Repeat);
            var (previous, _) = IconButton(Icons.Previous);
            var (playPause, playPauseIcon) = IconButton(Icons.Play);
            var (next, _) = IconButton(Icons.Next);
            playPause.Width = playPause.Height = SlimPlaySize;
            playPause.CornerRadius = new CornerRadius(SlimPlaySize / 2);
            playPause.Background = Palette.Accent;
            playPause.Padding = new Thickness(0);
            playPause.HorizontalContentAlignment = HorizontalAlignment.Center;
            playPause.VerticalContentAlignment = VerticalAlignment.Center;
            playPauseIcon.Foreground = Palette.OnAccent;
            previous.Click += async (_, _) => await TransportAsync(d.Ip, "prev");
            playPause.Click += async (_, _) => await TransportAsync(d.Ip, "onepause");
            next.Click += async (_, _) => await TransportAsync(d.Ip, "next");
            shuffle.Click += async (_, _) => await ToggleShuffleAsync(d.Ip);
            repeat.Click += async (_, _) => await CycleRepeatAsync(d.Ip);
            var transport = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center,
                Children = { previous, playPause, next }
            };
            _nowPlayingControls[d.Ip] = new NowPlayingControls(art, title, artist, detail, playing, playPause, playPauseIcon, previous, next,
                shuffle, shuffleIcon, repeat, repeatIcon, positionRow, position, elapsed, total);
            if (locked)
            {
                transport.IsEnabled = false;
                positionRow.IsEnabled = false;
            }

            var volume = members.Count > 1 ? BuildGroupVolumeRow(d.Ip, members) : BuildVolumeRow(d.Ip);
            volume.Margin = new Thickness(0);
            volume.VerticalAlignment = VerticalAlignment.Center;
            volume.MinWidth = 140;
            foreach (var slider in volume.GetLogicalDescendants().OfType<LevelSlider>()) slider.MinWidth = SlimSliderMinWidth;
            if (members.Count == 1) volume.IsEnabled = !locked;

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            if (abilities.Inputs || HasSourceButton(d.Ip))
            {
                var input = InputButton(d.Ip);
                input.IsEnabled = !locked;
                input.Width = 110;
                if (_inputLabels.TryGetValue(d.Ip, out var inputLabel)) inputLabel.TextAlignment = TextAlignment.Right;
                input.Padding = new Thickness(10, 4);
                input.MinHeight = 0;
                actions.Children.Add(input);
            }
            if (abilities.Power) actions.Children.Add(PowerButton(d.Ip, 16, 30));
            actions.Children.Add(LockButton(d.Ip, 18));
            var (bigPlayer, _) = IconPill(Icons.FullScreen, "Open the big player");
            bigPlayer.Classes.Add("flat");
            bigPlayer.Click += (_, _) => ShowNowPlayingView(d.Ip);
            actions.Children.Add(bigPlayer);
            actions.Children.Add(GroupSettingsButton(d.Ip, members));
            var (more, _) = IconPill(Icons.More, "More for this device");
            more.Classes.Add("flat");
            more.Click += async (_, _) =>
            {
                var choices = DeviceMenu(d, active, locked);
                choices.InsertRange(0, await SoundModeChoicesAsync(d.Ip, locked));
                if (abilities.Grouping)
                    choices.Insert(0, new DropdownChoice("Link devices…", false, !locked, () => ShowLinkDevicesAsync(d.Ip)));
                ShowDropdown(more, choices);
            };
            actions.Children.Add(more);

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,Auto,3*,Auto,2*,Auto"), ColumnSpacing = 16, Height = SlimRowHeight,
                Children = { art }
            };
            var transportHolder = _slimTransportWidth.Hold(transport, HorizontalAlignment.Center);
            var actionsHolder = _slimActionsWidth.Hold(actions, HorizontalAlignment.Right);
            foreach (var (control, column) in new (Control, int)[] { (who, 1), (song, 2), (transportHolder, 3), (volume, 4), (actionsHolder, 5) })
            {
                Grid.SetColumn(control, column);
                grid.Children.Add(control);
            }

            var card = new Border { Child = grid, Padding = new Thickness(12, 6), Margin = new Thickness(0, 0, 0, 8) };
            card.Classes.Add("card");
            if (active) card.Classes.Add("active");
            MakeCardSelectable(card, d, active, locked);
            TintCardFromArt(d.Ip, card, art);
            return card;
        }
    }
}
