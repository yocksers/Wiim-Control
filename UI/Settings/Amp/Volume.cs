using Avalonia.Controls;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class AudioSettingsPage(SettingsWindow window)
        {
            private readonly ComboBox _cboVolumeAmp = new FitComboBox();
            private readonly StackPanel _ampVolumeRows = new();
            private readonly SemaphoreSlim _ampVolumeGate = new(1, 1);
            private int _ampVolumeVersion;
            private readonly Panel _dynamicBassHost = new();

            public string? Ip => AmpOf(_cboVolumeAmp);

            public void FillDevices() => window.FillAmpCombo(_cboVolumeAmp);

            public Control Build()
            {
                var body = new StackPanel();
                var refresh = Pill("Refresh");
                refresh.Click += async (_, _) => await RefreshAudioSettingsAsync();
                var page = window.Page("Audio settings", null, [_cboVolumeAmp, refresh], body);
                body.Children.Add(BuildAmpVolumeCard(page));
                body.Children.Add(_soundModesHost);
                body.Children.Add(_dynamicBassHost);
                body.Children.Add(GroupDelayCard());
                body.Children.Add(SyncAudioCard());
                return page;
            }

            public Task RefreshAudioSettingsAsync() => Task.WhenAll(RefreshAmpVolumeAsync(), RefreshGroupDelayAsync());

            private Border BuildAmpVolumeCard(Control page)
            {
                ToolTip.SetTip(_cboVolumeAmp, "The device whose audio settings are shown. They're saved on the device.");
                _cboVolumeAmp.SelectionChanged += async (_, _) => { if (!window._loading) await RefreshAudioSettingsAsync(); };
                page.PropertyChanged += async (_, e) =>
                {
                    if (e.Property == IsVisibleProperty && page.IsVisible) await RefreshAudioSettingsAsync();
                };
                return Card("Device volume", _ampVolumeRows);
            }

            private async Task RefreshAmpVolumeAsync()
            {
                int version = ++_ampVolumeVersion;
                if (AmpOf(_cboVolumeAmp) is not { } ip)
                {
                    SetRows(_ampVolumeRows, [Muted("Add a WiiM device on the Devices page first.")]);
                    _soundModesHost.Children.Clear();
                    return;
                }
                if (_ampVolumeRows.Children.Count == 0) SetRows(_ampVolumeRows, [Muted("Loading…")]);
                var settingsTask = window._owner.GetVolumeSettingsAsync(ip);
                var bassTask = window._owner.GetDynamicBassAsync(ip);
                var modesTask = window._owner.GetSoundModesAsync(ip);
                await Task.WhenAll(settingsTask, bassTask, modesTask);
                if (version != _ampVolumeVersion) return;
                var settings = settingsTask.Result;
                ShowDynamicBass(ip, bassTask.Result);
                ShowSoundModes(ip, modesTask.Result);
                var rows = settings == null ? [Muted("Couldn't reach this device.")] : AmpVolumeRows(ip, settings);
                if (rows.Count == 0) rows.Add(Muted("This device has no volume settings."));
                SetRows(_ampVolumeRows, rows);
            }

            private void ShowDynamicBass(string ip, DynamicBassInfo? bass)
            {
                _dynamicBassHost.Children.Clear();
                if (bass == null) return;
                var slider = AmpSlider(bass.Min, bass.Max, bass.Level, v => v > 0 ? $"+{v} dB" : $"{v} dB", false, out var row);
                slider.ValueCommitted += async (_, _) =>
                {
                    int level = Math.Clamp(bass.Min + (int)Math.Round((slider.Value - bass.Min) / (double)bass.Step) * bass.Step, bass.Min, bass.Max);
                    if (!await window._owner.SetDynamicBassAsync(ip, level))
                        await Dialogs.MessageAsync(window, "The device didn't accept the change.", window._scale);
                    await RefreshAmpVolumeAsync();
                };
                _dynamicBassHost.Children.Add(Card("Dynamic Bass", LabeledRow("Bass boost", row),
                    Muted("Extra bass from the device's own speakers. RoomFit switches it off while it measures and turns it back on afterwards.")));
            }

            private List<Control> AmpVolumeRows(string ip, AmpSettings s)
            {
                var rows = new List<Control>();
                if (s.MaxVolume is int maxVolume)
                {
                    var slider = AmpSlider(1, 100, maxVolume, v => v.ToString(), false, out var row);
                    slider.ValueCommitted += async (_, _) => await ChangeAmpVolumeAsync(() => window._owner.SetMaxVolumeAsync(ip, slider.Value));
                    rows.Add(LabeledRow("Maximum volume", row));
                }
                if (s.ButtonVolumeStep is int buttonStep)
                {
                    var slider = AmpSlider(1, 10, Math.Clamp(buttonStep, 1, 10), v => v.ToString(), false, out var row);
                    slider.ValueCommitted += async (_, _) => await ChangeAmpVolumeAsync(() => window._owner.SetButtonVolumeStepAsync(ip, slider.Value));
                    var label = LabeledRow("Volume step for the knob and buttons", row);
                    ToolTip.SetTip(label, "How much the volume changes per click of the device's own volume knob or buttons");
                    rows.Add(label);
                }
                if (s.AutoHeadroom is bool autoHeadroom)
                {
                    var toggle = new ToggleSwitch { IsChecked = autoHeadroom };
                    toggle.IsCheckedChanged += async (_, _) => await ChangeAmpVolumeAsync(() => window._owner.SetAutoHeadroomAsync(ip, toggle.IsChecked == true));
                    var row = ToggleRow("Auto headroom", toggle);
                    ToolTip.SetTip(row, "Lowers the output level automatically, based on the volume, EQ and RoomFit, to prevent clipping");
                    rows.Add(row);
                    if (s.HeadroomGain is double gain)
                        rows.Add(LabeledRow("Headroom adjustment", Info(gain.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " dB")));
                }
                if (s.Loudness is bool loudness)
                {
                    var toggle = new ToggleSwitch { IsChecked = loudness };
                    toggle.IsCheckedChanged += async (_, _) => await ChangeAmpVolumeAsync(() => window._owner.SetLoudnessAsync(ip, toggle.IsChecked == true));
                    var row = ToggleRow("Loudness", toggle);
                    ToolTip.SetTip(row, "Adds bass and treble at low volume, so music still sounds full when it plays quietly");
                    rows.Add(row);
                }
                if (s.Channel is int channel)
                {
                    (int, string)[] choices = s.MonoChannel
                        ? [(ChannelStereo, "Stereo"), (ChannelMono, "Mono"), (ChannelLeft, "Left"), (ChannelRight, "Right")]
                        : [(ChannelStereo, "Stereo"), (ChannelLeft, "Left"), (ChannelRight, "Right")];
                    bool mono = s.MonoChannel;
                    var channels = SegmentSwitch(choices, choices.Any(c => c.Item1 == channel) ? channel : ChannelStereo, FieldWidth,
                        chosen => ChangeAmpVolumeAsync(() => window._owner.SetChannelModeAsync(ip, chosen, mono)));
                    var row = LabeledRow("Audio channel", channels);
                    ToolTip.SetTip(row, "Which channel the device plays when it plays on its own. In a group, use the LR button on the Devices page.");
                    rows.Add(row);
                }
                if (s.Balance is double balance)
                {
                    var slider = AmpSlider(-100, 100, (int)Math.Round(balance * 100), BalanceText, true, out var row);
                    slider.ValueCommitted += async (_, _) => await ChangeAmpVolumeAsync(() => window._owner.SetBalanceAsync(ip, slider.Value / 100.0));
                    rows.Add(LabeledRow("Balance", row));
                }
                if (s.FixedVolume is bool fixedVolume) rows.Add(FixedVolumeRow(ip, fixedVolume));
                if (s.Fade is bool fade)
                {
                    var toggle = new ToggleSwitch { IsChecked = fade };
                    toggle.IsCheckedChanged += async (_, _) => await ChangeAmpVolumeAsync(() => window._owner.SetFadeAsync(ip, toggle.IsChecked == true));
                    var row = ToggleRow("Fade-in & fade-out effects", toggle);
                    ToolTip.SetTip(row, "Smooth transitions between tracks, without clicks and pops.");
                    rows.Add(row);
                }
                if (s.VirtualX is bool virtualX)
                {
                    var toggle = new ToggleSwitch { IsChecked = virtualX };
                    toggle.IsCheckedChanged += async (_, _) => await ChangeAmpVolumeAsync(() => window._owner.SetVirtualXAsync(ip, toggle.IsChecked == true));
                    var row = ToggleRow("DTS Virtual:X", toggle);
                    ToolTip.SetTip(row, "Enhances virtual surround sound for a more immersive experience.");
                    rows.Add(row);
                }
                return rows;
            }

            private Control FixedVolumeRow(string ip, bool on)
            {
                var toggle = new ToggleSwitch { IsChecked = on };
                bool reverting = false;
                toggle.IsCheckedChanged += async (_, _) =>
                {
                    if (reverting) return;
                    bool wanted = toggle.IsChecked == true;
                    if (wanted && !await Dialogs.ConfirmAsync(window,
                            "Turning on fixed volume output sets the device volume to 100. This can make the sound suddenly much louder and could " +
                            "damage speakers or hearing. Only use it when an external amplifier, active speakers or a DAC controls the volume. " +
                            "Turn it on?", window._scale))
                    {
                        reverting = true;
                        toggle.IsChecked = false;
                        reverting = false;
                        return;
                    }
                    await ChangeAmpVolumeAsync(() => window._owner.SetFixedVolumeAsync(ip, wanted));
                };
                var row = ToggleRow("Fixed volume output", toggle);
                ToolTip.SetTip(row, "Keeps the device at volume 100 so an external amplifier, active speakers or a DAC controls the volume");
                return row;
            }

            private async Task ChangeAmpVolumeAsync(Func<Task<bool>> change)
            {
                await _ampVolumeGate.WaitAsync();
                bool ok;
                try { ok = await change(); }
                finally { _ampVolumeGate.Release(); }
                if (!ok) await Dialogs.MessageAsync(window, "The device didn't accept the change.", window._scale);
                if (_ampVolumeGate.CurrentCount == 0) return;
                await RefreshAmpVolumeAsync();
            }
        }
    }
}
