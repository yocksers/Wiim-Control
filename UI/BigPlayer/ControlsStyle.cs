using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private static readonly IBrush GlassBarBrush = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255));
        private readonly Button _npControlsButton = new();
        private const double UnderControlsScale = 0.8;
        private const double UnderControlsGap = 22;
        private readonly LayoutTransformControl _npUnder = new()
        {
            Width = StageCover, HorizontalAlignment = HorizontalAlignment.Left, IsVisible = false,
            LayoutTransform = new ScaleTransform(UnderControlsScale, UnderControlsScale)
        };
        private readonly StackPanel _npUnderPanel = new() { Width = StageCover / UnderControlsScale };

        private static bool CanPlaceControlsUnder(NowPlayingStyle style) =>
            style is NowPlayingStyle.Cover or NowPlayingStyle.Vinyl or NowPlayingStyle.Cassette or NowPlayingStyle.Cd or NowPlayingStyle.Gatefold
                or NowPlayingStyle.Mascot or NowPlayingStyle.Analyzer or NowPlayingStyle.VuMeter or NowPlayingStyle.LedMatrix or NowPlayingStyle.Fire;

        private static string ControlsStyleName(NowPlayingControlsStyle style) => $"Style {(int)style + 1}";

        private Button BuildControlsButton()
        {
            _npControlsButton.Classes.Add("pill");
            ToolTip.SetTip(_npControlsButton, "Show or hide the playback controls and the song text, and choose where they go and how the controls look");
            _npControlsButton.Click += (_, _) =>
            {
                var choices = new List<DropdownChoice>
                {
                    DropdownAction("Show controls", () => SetNowPlayingControls(true, null), NpControlsShown),
                    DropdownAction("Hide controls", () => SetNowPlayingControls(false, null), !_owner.NowPlayingControlsShown && !_owner.NowPlayingPlayerBar),
                    DropdownAction("Show the player bar", SetNowPlayingPlayerBar, _owner.NowPlayingPlayerBar),
                    DropdownAction("Show text", () => SetNowPlayingText(true), _owner.NowPlayingTextShown),
                    DropdownAction("Hide text", () => SetNowPlayingText(false), !_owner.NowPlayingTextShown)
                };
                if (NpStyle == NowPlayingStyle.Pixel)
                {
                    choices.Add(DropdownHeading("Artwork"));
                    choices.Add(DropdownAction("Pixelated artwork", () => SetPixelArtwork(true), _owner.PixelArtwork));
                    choices.Add(DropdownAction("Normal artwork", () => SetPixelArtwork(false), !_owner.PixelArtwork));
                }
                if (NpStyle == NowPlayingStyle.Polaroid)
                {
                    choices.Add(DropdownHeading("Artist photo"));
                    choices.Add(DropdownAction("Show the artist photo", () => SetPolaroidArtistPhoto(true), _owner.PolaroidArtistPhoto));
                    choices.Add(DropdownAction("Hide the artist photo", () => SetPolaroidArtistPhoto(false), !_owner.PolaroidArtistPhoto));
                }
                if (_npCoverCard.IsVisible)
                {
                    choices.Add(DropdownHeading("Station logo"));
                    choices.Add(DropdownAction("Show the station logo", () => SetNowPlayingStationLogo(true), _owner.NowPlayingStationLogo));
                    choices.Add(DropdownAction("Hide the station logo", () => SetNowPlayingStationLogo(false), !_owner.NowPlayingStationLogo));
                }
                if (NextUpAllowed(NpStyle))
                {
                    choices.Add(DropdownHeading("Next track"));
                    choices.Add(DropdownAction("Show the next track", () => SetNowPlayingNextUp(true), _owner.NowPlayingNextUp));
                    choices.Add(DropdownAction("Hide the next track", () => SetNowPlayingNextUp(false), !_owner.NowPlayingNextUp));
                }
                if (CanPlaceControlsUnder(NpStyle))
                {
                    choices.Add(DropdownHeading("Place controls"));
                    foreach (bool under in new[] { false, true })
                        choices.Add(DropdownAction(under ? "Under the artwork" : "On the artwork", () => SetControlsUnder(under), under == _owner.NowPlayingControlsUnder));
                    choices.Add(DropdownHeading("Place text"));
                    foreach (bool under in new[] { false, true })
                        choices.Add(DropdownAction(under ? "Under the artwork" : "On the artwork", () => SetTextUnder(under), under == _owner.NowPlayingTextUnder));
                }
                if (IsSplit(NpStyle))
                {
                    choices.Add(DropdownHeading("Clock"));
                    choices.Add(DropdownAction("Flip clock", () => SetSplitClockStyle(false), _owner.NowPlayingSplitClock && !_owner.NowPlayingAnalogClock));
                    choices.Add(DropdownAction("Analog clock", () => SetSplitClockStyle(true), _owner.NowPlayingSplitClock && _owner.NowPlayingAnalogClock));
                    if (_owner.NowPlayingSplitClock && !_owner.NowPlayingAnalogClock)
                    {
                        bool fullDay = _owner.NowPlayingClockHours == TwentyFourHourClock ||
                                       (_owner.NowPlayingClockHours == SystemClock && FlipClock.SystemTwentyFourHour);
                        choices.Add(DropdownHeading("Hours"));
                        choices.Add(DropdownAction("24-hour", () => SetClockHours(TwentyFourHourClock), fullDay));
                        choices.Add(DropdownAction("12-hour", () => SetClockHours(TwelveHourClock), !fullDay));
                    }
                    choices.Add(DropdownAction("Hide the clock", () => SetSplitClock(false), !_owner.NowPlayingSplitClock));
                    choices.Add(DropdownHeading("Artwork"));
                    choices.Add(DropdownAction("Fill the space", () => SetCoverFit(CoverFit.Fill), _owner.NowPlayingCoverFit == CoverFit.Fill));
                    choices.Add(DropdownAction("Show whole cover", () => SetCoverFit(CoverFit.Whole), _owner.NowPlayingCoverFit == CoverFit.Whole));
                    choices.Add(DropdownAction("Stretch to fill", () => SetCoverFit(CoverFit.Stretch), _owner.NowPlayingCoverFit == CoverFit.Stretch));
                    choices.Add(DropdownHeading("Album details"));
                    choices.Add(DropdownAction("Show album details", () => SetAlbumDetails(true), _owner.NowPlayingAlbumDetails));
                    choices.Add(DropdownAction("Hide album details", () => SetAlbumDetails(false), !_owner.NowPlayingAlbumDetails));
                }
                choices.Add(DropdownHeading("Corner clock"));
                choices.Add(DropdownAction("Show the corner clock", () => SetCornerClock(true), _owner.NowPlayingCornerClock));
                choices.Add(DropdownAction("Hide the corner clock", () => SetCornerClock(false), !_owner.NowPlayingCornerClock));
                if (_owner.NowPlayingCornerClock && !(IsSplit(NpStyle) && _owner.NowPlayingSplitClock && !_owner.NowPlayingAnalogClock))
                {
                    bool fullDay = _owner.NowPlayingClockHours == TwentyFourHourClock ||
                                   (_owner.NowPlayingClockHours == SystemClock && FlipClock.SystemTwentyFourHour);
                    choices.Add(DropdownHeading("Hours"));
                    choices.Add(DropdownAction("24-hour", () => SetClockHours(TwentyFourHourClock), fullDay));
                    choices.Add(DropdownAction("12-hour", () => SetClockHours(TwelveHourClock), !fullDay));
                }
                choices.Add(DropdownHeading("Style"));
                choices.AddRange(Enum.GetValues<NowPlayingControlsStyle>().Select(style =>
                    DropdownAction(ControlsStyleName(style), () => SetNowPlayingControls(true, style), style == _owner.NowPlayingControlsStyle)));
                ShowDropdown(_npControlsButton, choices);
            };
            ApplyNowPlayingControls();
            return _npControlsButton;
        }

        private Task SetControlsUnder(bool under)
        {
            if (under != _owner.NowPlayingControlsUnder) _owner.NowPlayingControlsUnder = under;
            ArrangeNowPlayingParts();
            PlaceNowPlayingControls();
            LayoutLyrics();
            return Task.CompletedTask;
        }

        private Task SetTextUnder(bool under)
        {
            if (under != _owner.NowPlayingTextUnder) _owner.NowPlayingTextUnder = under;
            ArrangeNowPlayingParts();
            PlaceNowPlayingControls();
            LayoutLyrics();
            return Task.CompletedTask;
        }

        private Task SetNowPlayingText(bool shown)
        {
            if (shown != _owner.NowPlayingTextShown) _owner.NowPlayingTextShown = shown;
            ArrangeNowPlayingParts();
            RefreshAlbumDetails();
            ApplyNowPlayingControls();
            LayoutLyrics();
            return Task.CompletedTask;
        }

        private void UpdateNowPlayingCards()
        {
            var style = NpStyle;
            bool movable = CanPlaceControlsUnder(style);
            bool controls = NpControlsShown && style != NowPlayingStyle.Pixel, text = _owner.NowPlayingTextShown && style is not (NowPlayingStyle.Polaroid or NowPlayingStyle.Pixel);
            ApplyPolaroidCaption();
            ApplyPixelText();
            ApplyPixelControls();
            bool controlsUnder = movable && _owner.NowPlayingControlsUnder, textUnder = movable && _owner.NowPlayingTextUnder;
            _npUnder.IsVisible = controls && controlsUnder || text && textUnder;
            if (_npControlCard != null)
                _npControlCard.IsVisible = style is not (NowPlayingStyle.StereoAnalyzer or NowPlayingStyle.VuMeters)
                    && (controls && !controlsUnder || text && !textUnder);
        }

        private Task SetNowPlayingControls(bool shown, NowPlayingControlsStyle? style)
        {
            if (style is { } chosen && chosen != _owner.NowPlayingControlsStyle)
            {
                _owner.NowPlayingControlsStyle = chosen;
                ArrangeNowPlayingParts();
            }
            if (shown != _owner.NowPlayingControlsShown) _owner.NowPlayingControlsShown = shown;
            if (_owner.NowPlayingPlayerBar)
            {
                _owner.NowPlayingPlayerBar = false;
                ArrangeNowPlayingParts();
                LayoutLyrics();
            }
            ApplyNowPlayingControls();
            return Task.CompletedTask;
        }

        private void ApplyNowPlayingControls()
        {
            bool shown = NpControlsShown;
            ApplyNowPlayingPlayerBar();
            _npControlsButton.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children =
                {
                    new TextBlock { Text = shown || _owner.NowPlayingPlayerBar || _owner.NowPlayingTextShown ? "Controls & Text" : "Controls & Text hidden", VerticalAlignment = VerticalAlignment.Center },
                    new PathIcon { Data = Icons.ChevronDown, Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center }
                }
            };
            _npBigButtonBar.IsVisible = _npBigPrevious.IsVisible = _npBigNext.IsVisible = shown;
            if (_npParts is { } parts) parts.ButtonBar.IsVisible = parts.VolumeRow.IsVisible = shown;
            UpdateNowPlayingCards();
            if (_npIp is { } ip && _npControls is { } controls && _statuses.ContainsKey(ip)) ApplyNowPlayingTo(ip, controls);
        }

        private void ApplyControlsStyle(NowPlayingParts p)
        {
            var style = _owner.NowPlayingControlsStyle;
            bool classic = style == NowPlayingControlsStyle.Classic;
            double gap = style switch { NowPlayingControlsStyle.Minimal => 14, NowPlayingControlsStyle.Glass => 12, _ => 18 };
            foreach (var (control, size) in new[] { (p.Shuffle, 20.0), (p.Repeat, 20.0), (p.Previous, 26.0), (p.Next, 26.0), (p.PlayPause, 34.0) })
                if (control is Button { Content: PathIcon icon }) icon.Width = icon.Height = size;

            p.Shuffle.HorizontalAlignment = classic ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            p.Repeat.HorizontalAlignment = classic ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            p.Previous.HorizontalAlignment = p.PlayPause.HorizontalAlignment = p.Next.HorizontalAlignment = HorizontalAlignment.Center;
            p.Shuffle.Margin = p.Repeat.Margin = p.PlayPause.Margin = classic ? default : new Thickness(gap / 2, 0);
            p.Previous.Margin = p.Next.Margin = classic ? new Thickness(gap, 0) : new Thickness(gap / 2, 0);
            _npVuButtons.Margin = _npVuSpacer.Margin = classic ? default : new Thickness(gap / 2, 0);
            _npVuButtons.Spacing = classic ? 0 : gap;
            SizeExtraButtonSpacer();

            bool glass = style == NowPlayingControlsStyle.Glass;
            foreach (var bar in new[] { p.ButtonBar, _npBigButtonBar })
            {
                bar.Background = glass ? GlassBarBrush : null;
                bar.CornerRadius = new CornerRadius(glass ? 40 : 0);
                bar.Padding = glass ? new Thickness(12, 6) : default;
                bar.HorizontalAlignment = glass ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            }

            bool slim = style == NowPlayingControlsStyle.Minimal;
            foreach (var slider in new[] { _npControls?.Position, _npVolume?.Slider })
            {
                if (slider == null) continue;
                slider.TrackThickness = slim ? 3 : 4;
                slider.KnobSize = slim ? 10 : 14;
            }
        }
    }
}
