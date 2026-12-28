using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using Avalonia.Input;
using Avalonia.Layout;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private static string StyleName(NowPlayingStyle style) => style switch
        {
            NowPlayingStyle.Vinyl => "Vinyl record",
            NowPlayingStyle.BigVinyl => "Big vinyl",
            NowPlayingStyle.Cassette => "Cassette tape",
            NowPlayingStyle.Cd => "CD",
            NowPlayingStyle.Ambient => "Ambient",
            NowPlayingStyle.Split => "Split screen",
            NowPlayingStyle.Lyrics => "Lyrics only",
            NowPlayingStyle.Gatefold => "Gatefold with track list",
            NowPlayingStyle.Mascot => "Mr. Speaksy",
            NowPlayingStyle.VuMeters or NowPlayingStyle.VuMeter => "VU meters",
            NowPlayingStyle.Analyzer or NowPlayingStyle.StereoAnalyzer => "Spectrum",
            NowPlayingStyle.LedMatrix => "Dot Matrix",
            NowPlayingStyle.Fire => "Fire",
            NowPlayingStyle.Polaroid => "Polaroid board",
            NowPlayingStyle.Pixel => "Pixel art",
            NowPlayingStyle.Nixie => "Nixie tubes",
            NowPlayingStyle.Gallery => "Gallery",
            NowPlayingStyle.Glance => "Glance",
            NowPlayingStyle.Coverflow => "Coverflow",
            _ => "Cover only"
        };

        private static bool IsAmbient(NowPlayingStyle style) => style == NowPlayingStyle.Ambient;

        private static bool IsFullLayout(NowPlayingStyle style) => style is NowPlayingStyle.Gallery or NowPlayingStyle.Glance or NowPlayingStyle.Coverflow;

        private void ApplyNowPlayingStyle()
        {
            var style = NpStyle;
            _npAppliedStyle = style;
            _owner.NowPlayingLayoutStyle = style;
            bool ambient = IsAmbient(style);
            _npDisc.IsVisible = _npSheen.IsVisible = style == NowPlayingStyle.Vinyl;
            _npBigDisc.IsVisible = _npBigControls.IsVisible = style == NowPlayingStyle.BigVinyl;
            _npCassette.IsVisible = style == NowPlayingStyle.Cassette;
            _npCd.IsVisible = _npCase.IsVisible = style == NowPlayingStyle.Cd;
            _npGatefold.IsVisible = style == NowPlayingStyle.Gatefold;
            bool lyricsOnly = style == NowPlayingStyle.Lyrics;
            bool split = IsSplit(style);
            _npAmbient.IsVisible = ambient;
            _npSplit.IsVisible = split;
            bool full = IsFullLayout(style);
            _npGallery.IsVisible = IsGallery(style);
            _npGlance.IsVisible = IsGlance(style);
            _npCoverflow.IsVisible = IsCoverflow(style);
            if (IsCoverflow(style)) ShowFlowCovers();
            _npStageBox.IsVisible = !ambient && !lyricsOnly && !split && !full;
            _npCoverCard.IsVisible = !ambient && !split && !full && style != NowPlayingStyle.BigVinyl;
            (_npStage.Width, _npStage.Height) = style switch
            {
                NowPlayingStyle.Vinyl => (DiscLeft + DiscSize, StageCover),
                NowPlayingStyle.BigVinyl => (BigDiscSize, BigDiscSize),
                NowPlayingStyle.Cassette => (CassetteLeft + CassetteWidth, StageCover),
                NowPlayingStyle.Cd => (CdLeft + CdSize, StageCover),
                NowPlayingStyle.Gatefold => (StageCover * 2, StageCover),
                NowPlayingStyle.Mascot => (MascotStageWidth, StageCover),
                NowPlayingStyle.VuMeters => (VuStageWidth, VuStageHeight),
                NowPlayingStyle.VuMeter => (AnalyzerStageWidth, StageCover),
                NowPlayingStyle.Analyzer or NowPlayingStyle.LedMatrix or NowPlayingStyle.Fire => (AnalyzerStageWidth, StageCover),
                NowPlayingStyle.StereoAnalyzer => (StereoStageWidth, StereoStageHeight),
                NowPlayingStyle.Polaroid => (PolaroidStageWidth, PolaroidStageHeight),
                NowPlayingStyle.Pixel => (PixelStageWidth, PixelStageHeight),
                NowPlayingStyle.Nixie => (NixieStageWidth, NixieStageHeight),
                _ => (StageCover, StageCover)
            };
            _npStyleButton.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children =
                {
                    new TextBlock { Text = StyleName(style), VerticalAlignment = VerticalAlignment.Center },
                    new PathIcon { Data = Icons.ChevronDown, Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center }
                }
            };
            ArrangeNowPlayingParts();
            ApplyStageFade();
            _npBackdropLevel = _owner.NowPlayingBrightness(style) / 100.0;
            BlendBackdrops(0);
            PlaceNowPlayingControls();
            ApplyLyricsVisibility();
            UpdateStageMotion();
            if (style == NowPlayingStyle.Gatefold) OpenGatefold();
            else _npGatefoldTimer.Stop();
            ApplyMascotStyle(style == NowPlayingStyle.Mascot);
            ApplyVuStyle(style);
            ApplyAnalyzerStyle(style);
            ApplyStereoAnalyzerStyle(style == NowPlayingStyle.StereoAnalyzer);
            ApplyPolaroidStyle(style);
            ApplyPixelStyle(style);
            ApplyNixieStyle(style);
            ApplyGlance(IsGlance(style));
            ApplyQueueState();
            ApplyCornerClock();
            QueueSettingsRefresh();
            ApplyNowPlayingControls();
            ApplySplitClock();
            if (_npOverlay.IsVisible) WakeNowPlaying();
        }

        private static Avalonia.Animation.Transitions FadeTransitions() =>
        [
            new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(400) }
        ];

        private const double TopBarZone = 80;
        private static readonly TimeSpan TopBarLinger = TimeSpan.FromMilliseconds(800);
        private static readonly TimeSpan TopBarShown = TimeSpan.FromSeconds(3);

        private void WakeNowPlaying()
        {
            ShowNowPlayingTopBar(TopBarShown);
            WakeNowPlayingControls();
        }

        private void WakeNowPlayingControls()
        {
            _npAmbientControls.Opacity = 1;
            _npIdleTimer.Stop();
            _npIdleTimer.Start();
        }

        private void ShowNowPlayingTopBar(TimeSpan shown)
        {
            _npTopBar.Opacity = 1;
            _npTopTimer.Stop();
            _npTopTimer.Interval = shown;
            _npTopTimer.Start();
        }

        private void OnNowPlayingPointer(PointerEventArgs e)
        {
            OnNowPlayingCursor(e);
            WakeNowPlayingControls();
            if (e.GetPosition(_npOverlay).Y <= TopBarZone) ShowNowPlayingTopBar(TopBarLinger);
        }

        private void HideNowPlayingTopBar()
        {
            if (_npTopBar.IsPointerOver || NowPlayingSettingsOpen || _npLyricsDelayFlyout.IsOpen || _npVuSensitivityFlyout.IsOpen) return;
            _npTopTimer.Stop();
            _npTopBar.Opacity = 0;
        }

        private void HideNowPlayingControls()
        {
            bool ambient = NpStyle == NowPlayingStyle.Ambient;
            if (ambient && _npAmbientControls.IsPointerOver) return;
            _npIdleTimer.Stop();
            if (ambient) _npAmbientControls.Opacity = 0;
        }

        private void PlaceNowPlayingControls()
        {
            if (_npControlPanel is not { } panel || _npControlCard is not { } card) return;
            var style = NpStyle;
            bool under = _owner.NowPlayingControlsUnder && CanPlaceControlsUnder(style);
            Decorator host = style switch
            {
                NowPlayingStyle.Ambient => _npAmbientControls,
                NowPlayingStyle.Gallery => _npGalleryCard,
                NowPlayingStyle.Glance => _npGlanceControls,
                NowPlayingStyle.Coverflow => _npCoverflowControls,
                _ => card
            };
            UpdateNowPlayingCards();
            PlaceUnderControls();
            if (panel.Parent == host) return;
            if (panel.Parent is Decorator previous) previous.Child = null;
            host.Child = panel;
        }

        private void PlaceUnderControls()
        {
            double left = ShadowRoom.Left + (NpStyle == NowPlayingStyle.Mascot ? MascotCoverLeft : 0) + (_npNextMargin ? NextUpRoom : 0);
            _npUnder.Margin = new Thickness(left, UnderControlsGap - ShadowRoom.Bottom, ShadowRoom.Right, ShadowRoom.Bottom);
        }

        private void RestartStageMotion()
        {
            foreach (var spinner in new[] { _npLabelSpin, _npBigLabelSpin, _npCdSpin }) spinner.Forget();
            _npCassetteReels?.Forget();
            _npDrifting = false;
            UpdateStageMotion();
            StartFlowFloat();
            if (_npMotion != BackgroundMotion.Off) StartBackdropMotion();
        }

        private bool _spinnerScaleHooked;

        private void ApplySpinnerScale()
        {
            if (!_spinnerScaleHooked)
            {
                _spinnerScaleHooked = true;
                _npStageBox.PropertyChanged += (_, e) => { if (e.Property == BoundsProperty) ApplySpinnerScale(); };
                _npStageBox.AttachedToVisualTree += (_, _) =>
                {
                    if (TopLevel.GetTopLevel(_npStageBox) is { } top) top.ScalingChanged += (_, _) => ApplySpinnerScale();
                    ApplySpinnerScale();
                };
            }
            double scale = StageScale() * (TopLevel.GetTopLevel(_npStageBox)?.RenderScaling ?? 1);
            foreach (var spinner in new[] { _npLabelSpin, _npBigLabelSpin, _npCdSpin }) spinner.CacheScale = scale;
            if (_npCassetteReels != null) _npCassetteReels.CacheScale = scale;
            if (scale <= 0) return;
            foreach (var part in _npStageBox.GetVisualDescendants().OfType<Control>())
                if (part.CacheMode is BitmapCache cache && Math.Abs(cache.RenderAtScale - scale) > scale * CacheScaleChange) cache.RenderAtScale = scale;
        }

        private void UpdateStageMotion()
        {
            ApplySpinnerScale();
            bool showing = NpShowing;
            bool playing = showing && _npControls?.Playing.IsVisible == true;
            var style = NpStyle;
            _npLabelSpin.Run(playing && style == NowPlayingStyle.Vinyl && !_npSwap);
            _npBigLabelSpin.Run(playing && style == NowPlayingStyle.BigVinyl && !_npFlip);
            _npCassetteReels?.Run(playing && style == NowPlayingStyle.Cassette && !_npSwap);
            _npCdSpin.Run(playing && style == NowPlayingStyle.Cd && !_npSwap);
            UpdateAmbientDrift(showing && IsAmbient(style));
            UpdateGalleryDrift(showing && IsGallery(style) && !RenderInfo.OnCpu && _owner.NowPlayingBackgroundMotion != BackgroundMotion.Off);
            UpdateBackdropMotion(showing && !IsAmbient(style) && !IsGallery(style) && !RenderInfo.OnCpu ? _owner.NowPlayingBackgroundMotion : BackgroundMotion.Off);
            UpdateFlowFlips(playing && IsCoverflow(style));
            UpdateFlowFloat(playing && IsCoverflow(style) && !RenderInfo.OnCpu);
            UpdateMascotTimer();
            UpdateVuMeters();
            UpdateAnalyzer();
            UpdateNixieClockTimer();
        }

        private void UpdateTapePacks()
        {
            double progress = NpTimed && _npControls is { } c ? (double)c.Position.Value / Math.Max(1, c.Position.Maximum) : 0.5;
            _npCassetteReels?.Wind(progress);
            UpdatePixelProgress();
            UpdateNixieProgress();
        }
    }
}
