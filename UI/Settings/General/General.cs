using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow : Window
    {
        private sealed partial class GeneralPage(SettingsWindow window)
        {
            private readonly ToggleSwitch _chkSuppress = new();
            private readonly ToggleSwitch _chkAutoStart = new();
            private readonly ToggleSwitch _chkStartMinimized = new();
            private readonly ToggleSwitch _chkStartFullScreen = new();
            private readonly ToggleSwitch _chkForwardMedia = new();
            private readonly ToggleSwitch _chkMediaControls = new();
            private readonly ToggleSwitch _chkPortal = new();
            private readonly TextBlock _computerProblem = new()
            {
                TextWrapping = TextWrapping.Wrap, Foreground = Palette.AccentText, Margin = new Thickness(0, 4, 0, 8), IsVisible = false
            };

            public void UpdateComputerProblem()
            {
                string? problem = window._owner.ComputerPlaybackProblem;
                _computerProblem.Text = problem ?? string.Empty;
                _computerProblem.IsVisible = problem != null;
            }

            private Border BuildArtworkCard()
            {
                var onlineArtwork = new ToggleSwitch { IsChecked = window._owner.OnlineArtwork };
                var artistPhoto = new ToggleSwitch { IsChecked = window._owner.ArtistPhotoFallback, IsEnabled = window._owner.OnlineArtwork };
                onlineArtwork.IsCheckedChanged += (_, _) =>
                {
                    window._owner.OnlineArtwork = onlineArtwork.IsChecked == true;
                    artistPhoto.IsEnabled = window._owner.OnlineArtwork;
                };
                artistPhoto.IsCheckedChanged += (_, _) => window._owner.ArtistPhotoFallback = artistPhoto.IsChecked == true;
                UpdateComputerProblem();
                return Card("Artwork",
                    ToggleRow("Look up artwork online", onlineArtwork),
                    Muted("Finds a cover for any track that comes without one, and for internet radio, including stations started in WiiM Home, " +
                          "it replaces the station logo with the song's cover. Warning: when this is on, the artist, title and album of those tracks, " +
                          "or the channel and title of a video, are sent to Deezer and Apple to find the cover, and to MusicBrainz when those two have none."),
                    ToggleRow("Use the artist's photo when no cover is found", artistPhoto),
                    Muted("Shows a photo of the artist from Deezer when no album cover can be found."),
                    _computerProblem);
            }

            private Border BuildTabletCard()
            {
                var tablet = new ToggleSwitch { IsChecked = window._owner.TabletMode };
                var rows = new List<Control>
                {
                    ToggleRow("Tablet mode", tablet),
                    Muted(OperatingSystem.IsWindows()
                        ? "For touchscreens: the touch keyboard opens whenever you press a text field, and closes again when you leave it."
                        : "For touchscreens: the Onboard on-screen keyboard opens whenever you press a text field, and closes again when you leave it.")
                };
                if (OperatingSystem.IsLinux())
                {
                    var onboard = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Palette.AccentText, Margin = new Thickness(0, 4, 0, 0) };
                    void ShowOnboardNote() => onboard.IsVisible = OnboardKeyboard.ProgramPath == null;
                    onboard.Text = "Onboard isn't installed. Install the \"onboard\" package from your distribution's software center, or with " +
                                   "\"sudo apt install onboard\" on Debian, Ubuntu and Mint, then switch Tablet mode on again.";
                    ShowOnboardNote();
                    tablet.IsCheckedChanged += (_, _) => ShowOnboardNote();
                    rows.Add(onboard);
                }
                tablet.IsCheckedChanged += (_, _) => window._owner.TabletMode = tablet.IsChecked == true;
                return Card("Touchscreen", rows.ToArray());
            }

            private readonly TextBlock _lblPortalStatus = new() { Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };

            private void ApplyVolumeKeysState(bool on) => _chkSuppress.IsEnabled = on;

            private void UpdatePortalStatus() => Dispatcher.UIThread.Post(() =>
                _lblPortalStatus.Text = window._owner._linuxShortcuts?.Status ?? "Not available");

            public void Load()
            {
                _chkSuppress.IsChecked = window._owner._suppress;
                ApplyVolumeKeysState(window._owner._volumeKeys);
                _chkAutoStart.IsChecked = IsAutoStartEnabled();
                _chkStartFullScreen.IsChecked = window._owner._startFullScreen;
                _chkStartMinimized.IsChecked = window._owner._startMinimized && !window._owner._startFullScreen;
                _chkForwardMedia.IsChecked = window._owner._forwardMediaKeys;
                _chkMediaControls.IsChecked = window._owner._mediaControls;
                _chkPortal.IsChecked = window._owner._linuxPortalShortcuts;
                UpdatePortalStatus();
            }

            public Control Build()
            {
                _chkSuppress.IsCheckedChanged += (_, _) => { if (window._loading) return; window._owner.SetSuppress(_chkSuppress.IsChecked == true); };
                _chkAutoStart.IsCheckedChanged += (_, _) => { if (window._loading) return; window._owner.SetAutoStartSetting(_chkAutoStart.IsChecked == true); };
                _chkStartMinimized.IsCheckedChanged += (_, _) =>
                {
                    if (window._loading) return;
                    window._owner.SetStartMinimized(_chkStartMinimized.IsChecked == true);
                    if (_chkStartMinimized.IsChecked == true) _chkStartFullScreen.IsChecked = false;
                };
                ToolTip.SetTip(_chkStartMinimized, OperatingSystem.IsMacOS()
                    ? "Start in the menu bar without opening this window. Starting Wiim Control again while it runs opens the window."
                    : "Start in the tray without opening this window. Starting Wiim Control again while it runs opens the window.");
                string startMinimizedLabel = OperatingSystem.IsMacOS() ? "Start minimized (in the menu bar)" : "Start minimized (in the tray)";
                _chkStartFullScreen.IsCheckedChanged += (_, _) =>
                {
                    if (window._loading) return;
                    window._owner.SetStartFullScreen(_chkStartFullScreen.IsChecked == true);
                    if (_chkStartFullScreen.IsChecked == true) _chkStartMinimized.IsChecked = false;
                };
                ToolTip.SetTip(_chkStartFullScreen, "Open the Wiim Control window in full screen, without borders. Press Esc or F11 to leave full screen.");
                var startFullScreenRow = ToggleRow("Open in full screen (borderless window)", _chkStartFullScreen);
                _chkMediaControls.IsCheckedChanged += (_, _) => { if (window._loading) return; window._owner.SetMediaControls(_chkMediaControls.IsChecked == true); };
                ToolTip.SetTip(_chkMediaControls, (OperatingSystem.IsWindows()
                    ? "Shows the track and cover in the media pop-up next to the Windows volume and on the lock screen, with play/pause, next and previous for the device."
                    : OperatingSystem.IsMacOS()
                        ? "Shows the track in Now Playing in Control Center and the menu bar, with play/pause, next, previous and the position bar for the device."
                        : "Shows the track in the desktop's media controls (MPRIS), with play/pause, next, previous and the position bar for the device.") +
                    " While Browse plays music on this computer, that is shown instead.");
                var mediaControlsRow = ToggleRow(OperatingSystem.IsWindows() ? "Show the device in the Windows media controls and on the lock screen"
                    : $"Show the device in the {MediaControlsName}", _chkMediaControls);
                var taskbarPlayer = new ToggleSwitch { IsChecked = window._owner.TaskbarPlayer };
                taskbarPlayer.IsCheckedChanged += (_, _) =>
                {
                    window._owner.TaskbarPlayer = taskbarPlayer.IsChecked == true;
                    window.UpdateTaskbar();
                };
                var taskbarRow = ToggleRow("Show the cover and player buttons in the taskbar", taskbarPlayer);
                ToolTip.SetTip(taskbarRow, "When you point at Wiim Control in the taskbar, the preview shows the active device's album cover, " +
                                           "with previous, play/pause and next buttons underneath.");
                _chkForwardMedia.IsCheckedChanged += async (_, _) =>
                {
                    if (window._loading) return;
                    window._owner.SetForwardMediaKeys(_chkForwardMedia.IsChecked == true);
                    if (!OperatingSystem.IsWindows() && _chkPortal.IsChecked == true)
                        await window._owner.SetLinuxPortalShortcutsAsync(true);
                };

                var cards = new StackPanel();
                if (OperatingSystem.IsWindows())
                {
                    cards.Children.Add(Card("Behavior",
                        ToggleRow("Suppress Windows volume OSD", _chkSuppress),
                        ToggleRow(AutoStart.Label, _chkAutoStart),
                        ToggleRow(startMinimizedLabel, _chkStartMinimized),
                        startFullScreenRow,
                        mediaControlsRow,
                        taskbarRow));
                }
                else if (OperatingSystem.IsLinux())
                {
                    cards.Children.Add(Card("Behavior", ToggleRow(AutoStart.Label, _chkAutoStart), ToggleRow(startMinimizedLabel, _chkStartMinimized),
                        startFullScreenRow, mediaControlsRow));
                    cards.Children.Add(BuildLinuxShortcutsCard());
                }
                else
                {
                    cards.Children.Add(Card("Behavior", ToggleRow(AutoStart.Label, _chkAutoStart), ToggleRow(startMinimizedLabel, _chkStartMinimized),
                        startFullScreenRow, mediaControlsRow));
                    cards.Children.Add(Card("Volume and media keys",
                        Muted("macOS doesn't let apps take over the volume keys. Set your own shortcuts on the Media keys page, " +
                              "or run these commands from the Shortcuts app or Automator:"),
                        CommandList()));
                }

                var scale = new FitComboBox();
                foreach (int percent in new[] { 80, 90, 100, 110, 125, 150, 175, 200 }) scale.Items.Add(ComboItem(percent, $"{percent}%"));
                var current = scale.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag is int p && p == window._owner._uiScalePercent);
                if (current == null)
                {
                    current = ComboItem(window._owner._uiScalePercent, $"{window._owner._uiScalePercent}%");
                    scale.Items.Add(current);
                }
                scale.SelectedItem = current;
                scale.SelectionChanged += (_, _) =>
                {
                    if ((scale.SelectedItem as ComboBoxItem)?.Tag is not int percent || percent == window._owner._uiScalePercent) return;
                    window._owner.SetUiScale(percent);
                    window.ApplyScale(percent);
                };
                cards.Children.Add(Card("Appearance", LabeledRow("Scale", scale), Muted("Makes this window bigger or smaller.")));
                if (TouchKeyboard.Supported) cards.Children.Add(BuildTabletCard());
                var holidays = new ToggleSwitch { IsChecked = window._owner.MascotHolidays };
                holidays.IsCheckedChanged += (_, _) => window._owner.MascotHolidays = holidays.IsChecked == true;
                cards.Children.Add(Card("Holidays",
                    ToggleRow("Celebrate holidays in the Mr. Speaksy style", holidays),
                    Muted("From 1 to 30 December Mr. Speaksy wears a Santa hat in the big player and snow falls. On 31 December Mr. Speaksy " +
                          "wears a party hat and sets off fireworks.")));
                var miniAuto = new ToggleSwitch { IsChecked = window._owner.MiniPlayerAuto };
                miniAuto.IsCheckedChanged += (_, _) => window._owner.MiniPlayerAuto = miniAuto.IsChecked == true;
                var miniOnTop = new ToggleSwitch { IsChecked = window._owner.MiniPlayerOnTop };
                miniOnTop.IsCheckedChanged += (_, _) => window._owner.MiniPlayerOnTop = miniOnTop.IsChecked == true;
                var compactOnTop = new ToggleSwitch { IsChecked = window._owner.MiniPlayerCompactOnTop };
                compactOnTop.IsCheckedChanged += (_, _) => window._owner.MiniPlayerCompactOnTop = compactOnTop.IsChecked == true;
                var miniReset = Pill("Reset positions");
                ToolTip.SetTip(miniReset, "Move the mini players back to the bottom-right corner of the screen, side by side at their normal size");
                miniReset.Click += (_, _) => window._owner.ResetMiniPlayerPlacement();
                cards.Children.Add(Card("Mini player",
                    ToggleRow("Open the mini player when the active device switches to Wi-Fi", miniAuto),
                    ToggleRow("Keep the mini player on top of other windows", miniOnTop),
                    ToggleRow("Keep the compact mini player on top of other windows", compactOnTop),
                    LabeledRow("Window positions and sizes", miniReset),
                    Muted("Open a mini player for any device with the mini player button on its card on the Devices page. You can have one open " +
                          "for each device. The button at the top of a mini player switches it between the full and the compact layout.")));
                var trackToasts = new ToggleSwitch { IsChecked = window._owner.TrackToasts };
                trackToasts.IsCheckedChanged += (_, _) => window._owner.TrackToasts = trackToasts.IsChecked == true;
                cards.Children.Add(Card("Song notifications",
                    ToggleRow("Show a notification when the song changes", trackToasts),
                    Muted("Shows the cover, title and artist of what the active device plays for a few seconds, in the same corner and size as " +
                          "the volume overlay (set on the Media keys page). Click it to open the mini player.")));
                var instantUpdates = new ToggleSwitch { IsChecked = window._owner.InstantUpdates };
                instantUpdates.IsCheckedChanged += (_, _) => window._owner.InstantUpdates = instantUpdates.IsChecked == true;
                var instantRow = ToggleRow("Instant updates from the devices", instantUpdates);
                ToolTip.SetTip(instantRow, "The devices tell Wiim Control right away when the track, playback or volume changes, instead of " +
                                           "Wiim Control asking every few seconds. Wiim Control listens on a network port for this, so your " +
                                           "firewall or macOS may ask for permission the first time.");
                cards.Children.Add(BuildArtworkCard());
                cards.Children.Add(Card("Network", instantRow));
                cards.Children.Add(OtherDevicesCard());
                cards.Children.Add(BuildBackupCard());
                var setup = Pill("Run setup again");
                setup.Click += async (_, _) => await window._owner.RunSetupAgainAsync();
                cards.Children.Add(Card("Setup", LabeledRow("Go through the first setup once more", setup)));

                var page = window.Page("General", null, [], cards);
                page.PropertyChanged += (_, e) =>
                {
                    if (e.Property == IsVisibleProperty && page.IsVisible) ApplyVolumeKeysState(window._owner._volumeKeys);
                };
                return page;
            }

            private Border OtherDevicesCard()
            {
                var otherDevices = new ToggleSwitch { IsChecked = window._owner.AllowOtherDevices };
                otherDevices.IsCheckedChanged += (_, _) => window._owner.AllowOtherDevices = otherDevices.IsChecked == true;
                return Card("Other devices",
                    ToggleRow("Allow adding other UPnP devices", otherDevices),
                    Muted("Discover also lists other network players, such as AV receivers and TVs. They're controlled with UPnP: volume, " +
                          "playback and what's playing. Turning this off removes the ones already added, so only WiiM devices are left."));
            }

            private Border BuildLinuxShortcutsCard()
            {
                _chkPortal.IsCheckedChanged += async (_, _) =>
                {
                    if (window._loading) return;
                    _chkPortal.IsEnabled = false;
                    bool wanted = _chkPortal.IsChecked == true;
                    bool ok = await window._owner.SetLinuxPortalShortcutsAsync(wanted);
                    if (wanted && !ok)
                    {
                        window._loading = true;
                        _chkPortal.IsChecked = false;
                        window._loading = false;
                    }
                    _chkPortal.IsEnabled = true;
                    UpdatePortalStatus();
                };
                if (window._owner._linuxShortcuts is { } shortcuts)
                {
                    shortcuts.StatusChanged += UpdatePortalStatus;
                    window.Closed += (_, _) => shortcuts.StatusChanged -= UpdatePortalStatus;
                }

                return Card("Keyboard shortcuts",
                    ToggleRow("Use the desktop's global shortcuts for the volume keys", _chkPortal),
                    _lblPortalStatus,
                    ToggleRow("Include the media keys (play/pause, next, previous)", _chkForwardMedia),
                    Muted("You can also set your own shortcuts on the Media keys page. If your desktop doesn't support global shortcuts, " +
                          "bind these commands to the keys in its keyboard settings instead:"),
                    CommandList());
            }

            private static StackPanel CommandList()
            {
                string exe = Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } appImage
                    ? appImage
                    : Environment.ProcessPath ?? "WiimControl";
                var commands = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
                foreach (var (argument, label) in new[]
                {
                    ("--volume-up", "Volume up"), ("--volume-down", "Volume down"), ("--mute", "Mute"),
                    ("--play-pause", "Play/pause"), ("--next", "Next track"), ("--previous", "Previous track"), ("--dynamic-eq", "Dynamic-EQ on/off")
                })
                {
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("140,*"), Margin = new Thickness(0, 3) };
                    row.Children.Add(new TextBlock { Text = label, Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center });
                    var command = new SelectableTextBlock
                    {
                        Text = $"\"{exe}\" {argument}", FontFamily = new FontFamily("monospace"), FontSize = 12.5,
                        TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(command, 1);
                    row.Children.Add(command);
                    commands.Children.Add(row);
                }
                return commands;
            }
        }
    }
}
