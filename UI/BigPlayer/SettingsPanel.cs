using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double SettingsPanelWidth = 380;
        private const double SettingsPanelTop = 44;
        private static readonly TimeSpan BrightnessSaveDelay = TimeSpan.FromMilliseconds(600);
        private readonly Border _npSettings = new()
        {
            Width = SettingsPanelWidth, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, SettingsPanelTop, 0, 0),
            Background = Palette.Card, BorderBrush = Palette.Input, BorderThickness = new Thickness(1, 0, 0, 0), IsVisible = false
        };
        private readonly StackPanel _npSettingsBody = new() { Margin = new Thickness(20, 0, 20, 12) };
        private readonly DispatcherTimer _npBrightnessSave = new() { Interval = BrightnessSaveDelay };
        private Button? _npSettingsButton;
        private bool _npSettingsRefreshQueued;
        private string? _npSoundModesIp;
        private SoundModeSettings? _npSoundModes;

        private bool NowPlayingSettingsOpen => _npSettings.IsVisible;

        private Button BuildSettingsButton()
        {
            var (button, _) = IconPill(Icons.Settings, "Customize the big player: controls, text, extras and background");
            button.Click += (_, _) => ShowNowPlayingSettings(!NowPlayingSettingsOpen);
            _npSettingsButton = button;
            ApplyNowPlayingControls();
            return button;
        }

        private Control BuildSettingsPanel()
        {
            var (close, _) = IconButton(Icons.Close);
            ToolTip.SetTip(close, "Close");
            close.Click += (_, _) => ShowNowPlayingSettings(false);
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(20, 14, 12, 4) };
            header.Children.Add(new TextBlock { Text = "Customize", FontSize = 18, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(close, 1);
            header.Children.Add(close);

            var reset = Pill("Reset to defaults");
            ToolTip.SetTip(reset, "Put the settings on this panel back to how they were from the start, for the current style");
            reset.Click += async (_, _) =>
            {
                await ResetNowPlayingSettingsAsync();
                RefreshNowPlayingSettings();
            };
            var gpu = new GpuIndicator();
            Grid.SetColumn(gpu, 1);
            var footer = new Border
            {
                Padding = new Thickness(20, 10, 20, 14), BorderBrush = Palette.Input, BorderThickness = new Thickness(0, 1, 0, 0),
                Child = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { reset, gpu } }
            };

            var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
            layout.Children.Add(header);
            var scroll = new ScrollViewer { Content = _npSettingsBody, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
            Grid.SetRow(scroll, 1);
            layout.Children.Add(scroll);
            Grid.SetRow(footer, 2);
            layout.Children.Add(footer);
            _npSettings.Child = layout;
            Grid.SetRowSpan(_npSettings, 2);
            _npBrightnessSave.Tick += (_, _) =>
            {
                _npBrightnessSave.Stop();
                _owner.SaveConfig();
            };
            _npOverlay.AddHandler(PointerPressedEvent, (_, e) =>
            {
                if (!NowPlayingSettingsOpen || e.Source is not Visual source) return;
                if (source == _npSettings || _npSettings.IsVisualAncestorOf(source)) return;
                if (_npSettingsButton != null && (source == _npSettingsButton || _npSettingsButton.IsVisualAncestorOf(source))) return;
                ShowNowPlayingSettings(false);
            }, RoutingStrategies.Tunnel, handledEventsToo: true);
            return _npSettings;
        }

        private void ShowNowPlayingSettings(bool show)
        {
            if (show == NowPlayingSettingsOpen) return;
            _npSettings.IsVisible = show;
            _npSettingsButton?.Classes.Set("accent", show);
            LayoutLyrics();
            if (show)
            {
                _npSoundModesIp = null;
                RefreshNowPlayingSettings();
                ShowNowPlayingTopBar(TopBarLinger);
            }
            else
            {
                if (_npBrightnessSave.IsEnabled)
                {
                    _npBrightnessSave.Stop();
                    _owner.SaveConfig();
                }
                _npSettingsBody.Children.Clear();
                WakeNowPlaying();
            }
        }

        private bool CloseNowPlayingSettings()
        {
            if (!NowPlayingSettingsOpen) return false;
            ShowNowPlayingSettings(false);
            return true;
        }

        private void QueueSettingsRefresh()
        {
            if (!NowPlayingSettingsOpen || _npSettingsRefreshQueued) return;
            _npSettingsRefreshQueued = true;
            Dispatcher.UIThread.Post(() =>
            {
                _npSettingsRefreshQueued = false;
                RefreshNowPlayingSettings();
            });
        }

        private Func<Task> Then(Func<Task> change) => async () =>
        {
            await change();
            QueueSettingsRefresh();
        };

        private void RefreshNowPlayingSettings()
        {
            if (!NowPlayingSettingsOpen) return;
            var body = _npSettingsBody.Children;
            body.Clear();
            var style = NpStyle;
            bool movable = CanPlaceControlsUnder(style);
            bool bar = _owner.NowPlayingPlayerBar;
            bool controls = _owner.NowPlayingControlsShown || bar;
            bool under = _owner.NowPlayingControlsUnder && movable;
            bool ownText = OwnText(style);

            body.Add(SettingsSection("Controls"));
            body.Add(SettingsSwitch("Show controls", controls, on => SetNowPlayingControls(on, null)));
            if (controls)
            {
                body.Add(movable
                    ? Segments(("On the artwork", !bar && !under, async () => { await SetNowPlayingControls(true, null); await SetControlsUnder(false); }),
                        ("Under the artwork", !bar && under, async () => { await SetNowPlayingControls(true, null); await SetControlsUnder(true); }),
                        ("Player bar", bar, SetNowPlayingPlayerBar))
                    : Segments(("In the player", !bar, () => SetNowPlayingControls(true, null)), ("Player bar", bar, SetNowPlayingPlayerBar)));
                if (!bar && !OwnControls(style))
                {
                    body.Add(SettingsLabel("Look"));
                    var looks = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto") };
                    foreach (var look in Enum.GetValues<NowPlayingControlsStyle>())
                    {
                        var tile = LookTile(look, look == _owner.NowPlayingControlsStyle);
                        Grid.SetColumn(tile, (int)look % 2);
                        Grid.SetRow(tile, (int)look / 2);
                        looks.Children.Add(tile);
                    }
                    body.Add(looks);
                }
                body.Add(SettingsSwitch("Seek bar", _owner.NowPlayingSeekBar, SetSeekBar));
                body.Add(SettingsSwitch("Volume bar", _owner.NowPlayingVolumeBar, SetVolumeBar));
                if ((_owner.NowPlayingSeekBar || _owner.NowPlayingVolumeBar) && (bar || !OwnControls(style)))
                {
                    body.Add(SettingsLabel("Bar color"));
                    body.Add(Segments((Palette.Accent.Color == StandardAccent ? "Blue" : "Theme color", !_owner.NowPlayingWhiteBars, () => SetWhiteBars(false)),
                        ("White", _owner.NowPlayingWhiteBars, () => SetWhiteBars(true))));
                }
                body.Add(TransparencyRow());
            }

            if (style != NowPlayingStyle.Lyrics)
            {
                body.Add(SettingsSection("Text"));
                body.Add(SettingsSwitch("Show song text", _owner.NowPlayingTextShown, SetNowPlayingText));
                if (_owner.NowPlayingTextShown && movable && !ownText)
                    body.Add(Segments(("On the artwork", !_owner.NowPlayingTextUnder, () => SetTextUnder(false)),
                        ("Under the artwork", _owner.NowPlayingTextUnder, () => SetTextUnder(true))));
                if (_owner.NowPlayingTextShown && !ownText && !TextOnPanel(style))
                    body.Add(SettingsSwitch("Dark background behind the text", _owner.NowPlayingTextBackdrop, SetTextBackdrop));
            }

            if (QuickSoundModes(_npIp) && _npIp is { } soundIp)
            {
                if (_npSoundModesIp != soundIp)
                {
                    _npSoundModesIp = soundIp;
                    _npSoundModes = null;
                    _ = LoadPanelSoundModesAsync(soundIp);
                }
                if (_npSoundModes is { DolbyModes.Count: > 0 } modes)
                {
                    body.Add(SettingsSection("Sound mode"));
                    body.Add(Segments(modes.DolbyModes.Select(mode => (DolbyModeName(mode),
                        string.Equals(mode, modes.DolbyMode, StringComparison.OrdinalIgnoreCase),
                        (Func<Task>)(() => SetPanelSoundModeAsync(soundIp, mode)))).ToArray()));
                }
            }

            if (IsGlance(style))
            {
                body.Add(SettingsSection("Clock"));
                body.Add(HoursSegments());
            }
            else body.Add(SettingsSection("Extras"));
            if (_npCoverCard.IsVisible) body.Add(SettingsSwitch("Station logo on radio covers", _owner.NowPlayingStationLogo, SetNowPlayingStationLogo));
            if (NextUpAllowed(style)) body.Add(SettingsSwitch("Next track beside the cover", _owner.NowPlayingNextUp, SetNowPlayingNextUp));
            bool cornerClock = _owner.NowPlayingCornerClock && !IsGlance(style);
            if (!IsGlance(style)) body.Add(SettingsSwitch("Corner clock", _owner.NowPlayingCornerClock, SetCornerClock));
            bool splitFlip = IsSplit(style) && _owner.NowPlayingSplitClock && !_owner.NowPlayingAnalogClock;
            if (cornerClock)
            {
                var corner = ShownClockCorner;
                body.Add(SettingsLabel("Position"));
                if (IsGallery(style))
                    body.Add(Segments(("Top-left", corner == OsdCorner.TopLeft, () => SetClockCorner(OsdCorner.TopLeft)),
                        ("Top-right", corner == OsdCorner.TopRight, () => SetClockCorner(OsdCorner.TopRight)),
                        ("Bottom-right", corner == OsdCorner.BottomRight, () => SetClockCorner(OsdCorner.BottomRight))));
                else body.Add(Segments(("Top-left", corner == OsdCorner.TopLeft, () => SetClockCorner(OsdCorner.TopLeft)),
                    ("Top-right", corner == OsdCorner.TopRight, () => SetClockCorner(OsdCorner.TopRight))));
                if (!IsGallery(style)) body.Add(Segments(("Bottom-left", corner == OsdCorner.BottomLeft, () => SetClockCorner(OsdCorner.BottomLeft)),
                    ("Bottom-right", corner == OsdCorner.BottomRight, () => SetClockCorner(OsdCorner.BottomRight))));
            }
            if (cornerClock && !splitFlip) body.Add(HoursSegments());

            if (style is NowPlayingStyle.Pixel or NowPlayingStyle.Polaroid or NowPlayingStyle.Nixie || IsSplit(style) || HasChannelChoice(style))
            {
                body.Add(SettingsSection(StyleName(style)));
                if (HasChannelChoice(style))
                {
                    bool stereo = IsStereoStyle(style);
                    body.Add(SettingsLabel("Channels"));
                    body.Add(Segments(("Combined", !stereo, () => SetStyleChannels(false)), ("Left and right", stereo, () => SetStyleChannels(true))));
                }
                if (style == NowPlayingStyle.Pixel) body.Add(SettingsSwitch("Pixelated artwork", _owner.PixelArtwork, SetPixelArtwork));
                if (style == NowPlayingStyle.Nixie)
                {
                    body.Add(SettingsLabel("Clock"));
                    body.Add(HoursSegments());
                    var art = _owner.NixieArtwork;
                    body.Add(SettingsLabel("Artwork"));
                    body.Add(Segments(("Glow tube", art == NixieArtPlace.Tube, () => SetNixieArtwork(NixieArtPlace.Tube)),
                        ("Corner", art == NixieArtPlace.Corner, () => SetNixieArtwork(NixieArtPlace.Corner)),
                        ("Off", art == NixieArtPlace.Off, () => SetNixieArtwork(NixieArtPlace.Off))));
                }
                if (style == NowPlayingStyle.Polaroid) body.Add(SettingsSwitch("Artist photo", _owner.PolaroidArtistPhoto, SetPolaroidArtistPhoto));
                if (IsSplit(style))
                {
                    body.Add(SettingsLabel("Clock"));
                    body.Add(Segments(("Flip clock", splitFlip, () => SetSplitClockStyle(false)),
                        ("Analog clock", _owner.NowPlayingSplitClock && _owner.NowPlayingAnalogClock, () => SetSplitClockStyle(true)),
                        ("No clock", !_owner.NowPlayingSplitClock, () => SetSplitClock(false))));
                    if (splitFlip) body.Add(HoursSegments());
                    body.Add(SettingsLabel("Artwork"));
                    body.Add(Segments(("Fill the space", _owner.NowPlayingCoverFit == CoverFit.Fill, () => SetCoverFit(CoverFit.Fill)),
                        ("Whole cover", _owner.NowPlayingCoverFit == CoverFit.Whole, () => SetCoverFit(CoverFit.Whole)),
                        ("Stretch", _owner.NowPlayingCoverFit == CoverFit.Stretch, () => SetCoverFit(CoverFit.Stretch))));
                    body.Add(SettingsSwitch("Album details", _owner.NowPlayingAlbumDetails, SetAlbumDetails));
                }
            }

            body.Add(SettingsSection("Background"));
            body.Add(BrightnessRow());
            body.Add(SettingsLabel("Motion"));
            var motion = _owner.NowPlayingBackgroundMotion;
            Task Motion(BackgroundMotion chosen)
            {
                SetBackdropMotion(chosen);
                return Task.CompletedTask;
            }
            if (IsGallery(style))
                body.Add(Segments(("Still", motion == BackgroundMotion.Off, () => Motion(BackgroundMotion.Off)),
                    ("Slow drift", motion != BackgroundMotion.Off, () => Motion(BackgroundMotion.Drift))));
            else body.Add(Segments(("Still", motion == BackgroundMotion.Off, () => Motion(BackgroundMotion.Off)),
                ("Slow drift", motion == BackgroundMotion.Drift, () => Motion(BackgroundMotion.Drift)),
                ("Fast drift", motion == BackgroundMotion.Underwater, () => Motion(BackgroundMotion.Underwater))));
            if (IsAmbient(style)) body.Add(SettingsNote("The Ambient style always moves its background in its own way."));
            else if (RenderInfo.OnCpu && motion != BackgroundMotion.Off)
                body.Add(SettingsNote("Background motion is paused because this computer draws the big player with the processor instead of the graphics card."));
        }

        private Task SetStyleChannels(bool stereo)
        {
            _owner.ChooseStereo(NpStyle, stereo);
            ApplyNowPlayingStyle();
            return Task.CompletedTask;
        }

        private async Task LoadPanelSoundModesAsync(string ip)
        {
            var modes = await _owner.GetSoundModesAsync(ip);
            if (_npSoundModesIp != ip) return;
            _npSoundModes = modes;
            QueueSettingsRefresh();
        }

        private async Task SetPanelSoundModeAsync(string ip, string mode)
        {
            if (await RefuseLockedAsync(ip)) return;
            if (!await _owner.SetDolbyModeAsync(ip, mode))
                await Dialogs.MessageAsync(_npWindow ?? (Window)this, "The device didn't accept the change.", _scale);
            if (_npSoundModesIp == ip) _npSoundModes = await _owner.GetSoundModesAsync(ip);
        }

        private Control HoursSegments()
        {
            bool fullDay = ClockFullDay;
            return Segments(("24-hour", fullDay, () => SetClockHours(TwentyFourHourClock)), ("12-hour", !fullDay, () => SetClockHours(TwelveHourClock)));
        }

        private Control BrightnessRow()
        {
            return PercentRow("Brightness", _owner.NowPlayingBrightness(NpStyle), 100, () => DefaultNowPlayingBrightness(NpStyle), "Back to the default brightness for this style", brightness =>
            {
                _owner.SetNowPlayingBrightness(NpStyle, brightness, save: false);
                _npBackdropLevel = brightness / 100.0;
                BlendBackdrops(0);
            });
        }

        private static readonly Color StandardAccent = Color.Parse("#5B5BF6");

        private Control TransparencyRow() =>
            PercentRow("Transparency", _owner.NowPlayingControlsTransparency, MostControlsTransparency, () => 0, "Back to controls you can't see through", percent =>
            {
                _owner.SetNowPlayingControlsTransparency(percent, save: false);
                ApplyControlsTransparency();
            });

        private Control PercentRow(string label, int level, int most, Func<int> usual, string usualTip, Action<int> change)
        {
            var value = new TextBlock { Text = $"{level}%", Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center };
            var slider = new Slider { Minimum = 0, Maximum = most, Value = level, TickFrequency = 1, IsSnapToTickEnabled = true, Margin = new Thickness(0, -4, 0, 0) };
            var standard = new Button
            {
                Content = "Default", FontSize = 11, Padding = new Thickness(8, 2), MinHeight = 0, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };
            ToolTip.SetTip(standard, usualTip);
            standard.Click += (_, _) => slider.Value = usual();
            slider.PropertyChanged += (_, e) =>
            {
                if (e.Property != Avalonia.Controls.Primitives.RangeBase.ValueProperty) return;
                int percent = (int)Math.Round(slider.Value);
                value.Text = $"{percent}%";
                change(percent);
                _npBrightnessSave.Stop();
                _npBrightnessSave.Start();
            };
            var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(0, 4, 0, 0) };
            top.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(value, 1);
            top.Children.Add(value);
            Grid.SetColumn(standard, 2);
            top.Children.Add(standard);
            return new StackPanel { Children = { top, slider } };
        }

        private static TextBlock SettingsSection(string text) => new()
        {
            Text = Loc.T(text).ToUpper(System.Globalization.CultureInfo.CurrentCulture), FontSize = 11, LetterSpacing = 0.8, Classes = { "dim" },
            Margin = new Thickness(0, 18, 0, 6)
        };

        private static TextBlock SettingsLabel(string text) => new() { Text = text, Classes = { "small", "muted" }, Margin = new Thickness(0, 10, 0, 6) };

        private static TextBlock SettingsNote(string text) => new()
        {
            Text = text, Classes = { "small", "dim" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0)
        };

        private Control SettingsSwitch(string text, bool on, Func<bool, Task> change)
        {
            var toggle = new ToggleSwitch { IsChecked = on, OnContent = null, OffContent = null, MinWidth = 0 };
            toggle.IsCheckedChanged += async (_, _) => await Then(() => change(toggle.IsChecked == true))();
            var row = ToggleRow(text, toggle);
            row.Margin = new Thickness(0, 1);
            return row;
        }

        private Control Segments(params (string Label, bool On, Func<Task> Pick)[] items)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(',', items.Select(_ => "*"))) };
            for (int i = 0; i < items.Length; i++)
            {
                var (label, on, pick) = items[i];
                var button = new Button
                {
                    Content = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12.5 },
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
                    Padding = new Thickness(4, 6), MinHeight = 0, Margin = new Thickness(i == 0 ? 0 : 2, 0, 0, 0)
                };
                button.Classes.Add("pill");
                button.Classes.Add(on ? "accent" : "flat");
                button.Click += async (_, _) =>
                {
                    if (!on) await Then(pick)();
                };
                Grid.SetColumn(button, i);
                grid.Children.Add(button);
            }
            return new Border { Background = Palette.Input, CornerRadius = new CornerRadius(20), Padding = new Thickness(3), Margin = new Thickness(0, 4, 0, 2), Child = grid };
        }

        private Control LookTile(NowPlayingControlsStyle look, bool on)
        {
            const double width = 96, height = 40;
            var picture = new Canvas { Width = width, Height = height };
            if (look == NowPlayingControlsStyle.Inline)
            {
                picture.Children.Add(Place(new Rectangle { Width = width - 20, Height = 3, RadiusX = 1.5, RadiusY = 1.5, Fill = Palette.TextMuted }, 10, 9));
                foreach (var (size, x) in new[] { (7.0, 10.0), (11.0, 21.0), (7.0, 36.0) })
                    picture.Children.Add(Place(new Ellipse { Width = size, Height = size, Fill = Palette.Text }, x, 28 - size / 2));
                picture.Children.Add(Place(new Rectangle { Width = 36, Height = 3, RadiusX = 1.5, RadiusY = 1.5, Fill = Palette.TextMuted }, width - 46, 27));
                picture.Children.Add(Place(new Ellipse { Width = 7, Height = 7, Fill = Palette.Text }, width - 34, 25));
            }
            else
            {
                if (look == NowPlayingControlsStyle.Glass)
                    picture.Children.Add(Place(new Rectangle { Width = 64, Height = 18, RadiusX = 9, RadiusY = 9, Fill = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)) }, 16, 4));
                double dot = look == NowPlayingControlsStyle.Minimal ? 6 : 7, big = look == NowPlayingControlsStyle.Minimal ? 9 : 11;
                foreach (var (size, x) in new[] { (dot, 34.0), (big, width / 2 - big / 2), (dot, width - 34 - dot) })
                    picture.Children.Add(Place(new Ellipse { Width = size, Height = size, Fill = Palette.Text }, x, 13 - size / 2));
                double lineTop = look == NowPlayingControlsStyle.Classic ? 30 : 32;
                picture.Children.Add(Place(new Rectangle
                {
                    Width = width - 20, Height = look == NowPlayingControlsStyle.Minimal ? 2 : 3, RadiusX = 1.5, RadiusY = 1.5, Fill = Palette.TextMuted
                }, 10, lineTop));
            }
            var button = new Button
            {
                Content = new StackPanel
                {
                    Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center,
                    Children = { picture, new TextBlock { Text = ControlsStyleName(look), Classes = { "small", "muted" }, HorizontalAlignment = HorizontalAlignment.Center } }
                },
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new Thickness(4, 6),
                Margin = new Thickness((int)look % 2 == 0 ? 0 : 3, (int)look / 2 == 0 ? 0 : 6, (int)look % 2 == 0 ? 3 : 0, 0),
                Background = Palette.Input, BorderBrush = on ? Palette.Accent : Brushes.Transparent, BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(10)
            };
            ToolTip.SetTip(button, $"Use {ControlsStyleName(look)} for the controls");
            button.Click += async (_, _) =>
            {
                if (!on) await Then(() => SetNowPlayingControls(true, look))();
            };
            return button;
        }

        private async Task ResetNowPlayingSettingsAsync()
        {
            var style = NpStyle;
            await SetNowPlayingControls(true, NowPlayingControlsStyle.Classic);
            await SetControlsUnder(false);
            await SetSeekBar(true);
            await SetVolumeBar(true);
            await SetWhiteBars(false);
            _owner.SetNowPlayingControlsTransparency(0, save: true);
            ApplyControlsTransparency();
            await SetNowPlayingText(true);
            await SetTextUnder(false);
            await SetTextBackdrop(false);
            await SetNowPlayingStationLogo(true);
            if (NextUpAllowed(style)) await SetNowPlayingNextUp(false);
            if (!IsGlance(style)) await SetCornerClock(false);
            if (style == NowPlayingStyle.Pixel) await SetPixelArtwork(true);
            if (style == NowPlayingStyle.Nixie) await SetNixieArtwork(NixieArtPlace.Tube);
            if (style == NowPlayingStyle.Polaroid) await SetPolaroidArtistPhoto(true);
            if (IsSplit(style))
            {
                await SetSplitClockStyle(false);
                await SetCoverFit(CoverFit.Fill);
                await SetAlbumDetails(false);
            }
            SetBackdropMotion(BackgroundMotion.Off);
            int brightness = DefaultNowPlayingBrightness(style);
            _npBrightnessSave.Stop();
            _owner.SetNowPlayingBrightness(style, brightness, save: true);
            _npBackdropLevel = brightness / 100.0;
            BlendBackdrops(0);
        }
    }
}
