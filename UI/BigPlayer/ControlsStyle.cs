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

        private static bool OwnControls(NowPlayingStyle style) => style is NowPlayingStyle.Pixel or NowPlayingStyle.Nixie;

        private static bool OwnText(NowPlayingStyle style) => style is NowPlayingStyle.Polaroid or NowPlayingStyle.Pixel or NowPlayingStyle.Nixie;

        private static string ControlsStyleName(NowPlayingControlsStyle style) => $"Style {(int)style + 1}";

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

        private Task SetTextBackdrop(bool on)
        {
            _owner.NowPlayingTextBackdrop = on;
            ArrangeNowPlayingParts();
            ApplyAlbumDetailsBackdrop();
            _npAlbumKey = string.Empty;
            RefreshAlbumDetails();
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
            bool controls = NpControlsShown && !OwnControls(style), text = _owner.NowPlayingTextShown && !OwnText(style);
            ApplyPolaroidCaption();
            ApplyPixelText();
            ApplyPixelControls();
            ApplyNixieText();
            ApplyNixieControls();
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
            _npBigButtonBar.IsVisible = _npBigPrevious.IsVisible = _npBigNext.IsVisible = shown;
            if (_npParts is { } parts) parts.ButtonBar.IsVisible = parts.VolumeRow.IsVisible = shown;
            UpdateNowPlayingCards();
            if (_npIp is { } ip && _npControls is { } controls && _statuses.ContainsKey(ip)) ApplyNowPlayingTo(ip, controls);
        }

        private readonly Grid _npInlineRow = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        private readonly PathIcon _npInlineLoud = new()
        {
            Data = Icons.Volume, Width = 18, Height = 18, Foreground = Brushes.White, Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0), IsHitTestVisible = false
        };

        private bool InlineControls => _owner.NowPlayingControlsStyle == NowPlayingControlsStyle.Inline && _npPartsLayout != NowPlayingStyle.BigVinyl;

        private Control InlineRow(NowPlayingParts p)
        {
            _npInlineRow.Children.Clear();
            Grid.SetColumn(p.ButtonBar, 0);
            Grid.SetColumn(p.VolumeRow, 1);
            _npInlineRow.Children.AddRange([p.ButtonBar, p.VolumeRow]);
            return _npInlineRow;
        }

        private void ApplyControlsStyle(NowPlayingParts p)
        {
            var style = _owner.NowPlayingControlsStyle;
            bool inline = InlineControls;
            bool classic = style == NowPlayingControlsStyle.Classic || style == NowPlayingControlsStyle.Inline && !inline;
            double gap = style switch { NowPlayingControlsStyle.Minimal => 14, NowPlayingControlsStyle.Glass => 12, NowPlayingControlsStyle.Inline => 10, _ => 18 };
            double small = inline ? 18 : 20, skip = inline ? 28 : 26;
            foreach (var (control, size) in new[] { (p.Shuffle, small), (p.Repeat, small), (p.Previous, skip), (p.Next, skip), (p.PlayPause, 34.0) })
                if (control is Button { Content: PathIcon icon }) icon.Width = icon.Height = size;
            if (p.Previous is Button { Content: PathIcon back }) back.Data = inline ? Icons.Rewind : Icons.Previous;
            if (p.Next is Button { Content: PathIcon forward }) forward.Data = inline ? Icons.FastForward : Icons.Next;

            (Control Part, int Column)[] columns = inline
                ? [(p.Previous, 0), (p.PlayPause, 1), (p.Next, 2), (p.Shuffle, 3), (p.Repeat, 4), (_npVuButtons, 5), (_npVuSpacer, 6)]
                : [(p.Shuffle, 0), (_npVuSpacer, 1), (p.Previous, 2), (p.PlayPause, 3), (p.Next, 4), (_npVuButtons, 5), (p.Repeat, 6)];
            foreach (var (part, column) in columns) Grid.SetColumn(part, column);

            if (inline)
            {
                foreach (var part in new[] { p.Shuffle, p.Repeat, p.Previous, p.PlayPause, p.Next })
                {
                    part.HorizontalAlignment = HorizontalAlignment.Center;
                    part.Margin = new Thickness(gap / 2, 0);
                }
                p.Previous.Margin = new Thickness(0, 0, gap / 2, 0);
            }
            else
            {
                p.Shuffle.HorizontalAlignment = classic ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                p.Repeat.HorizontalAlignment = classic ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                p.Previous.HorizontalAlignment = p.PlayPause.HorizontalAlignment = p.Next.HorizontalAlignment = HorizontalAlignment.Center;
                p.Shuffle.Margin = p.Repeat.Margin = p.PlayPause.Margin = classic ? default : new Thickness(gap / 2, 0);
                p.Previous.Margin = p.Next.Margin = classic ? new Thickness(gap, 0) : new Thickness(gap / 2, 0);
            }
            _npVuButtons.Margin = _npVuSpacer.Margin = classic ? default : new Thickness(gap / 2, 0);
            _npVuButtons.Spacing = classic ? 0 : gap;
            SizeExtraButtonSpacer();
            if (inline) _npVuSpacer.Width = 0;

            bool glass = style == NowPlayingControlsStyle.Glass;
            foreach (var bar in new[] { p.ButtonBar, _npBigButtonBar })
            {
                bar.Background = glass ? GlassBarBrush : null;
                bar.CornerRadius = new CornerRadius(glass ? 40 : 0);
                bar.Padding = glass ? new Thickness(12, 6) : default;
                bar.HorizontalAlignment = glass ? HorizontalAlignment.Center : inline && bar == p.ButtonBar ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            }

            bool slim = style == NowPlayingControlsStyle.Minimal;
            foreach (var slider in new[] { _npControls?.Position, _npVolume?.Slider })
            {
                if (slider == null) continue;
                slider.TrackThickness = slim ? 3 : 4;
                slider.KnobSize = slim ? 10 : 14;
            }

            if (_npControls is { } c) LayoutPositionRow(c.PositionRow, c.Position, c.Elapsed, c.Total, inline);
            Detach(_npInlineLoud);
            if (p.VolumeRow is Grid volumeRow && _npVolume is { } volume)
            {
                volume.Value.IsVisible = !inline;
                volumeRow.Margin = inline ? new Thickness(24, 10, 0, 0) : new Thickness(0, 14, 0, 0);
                volumeRow.VerticalAlignment = inline ? VerticalAlignment.Center : VerticalAlignment.Stretch;
                if (inline)
                {
                    Grid.SetColumn(_npInlineLoud, 3);
                    volumeRow.Children.Add(_npInlineLoud);
                }
                ApplyInlineMuteIcon();
            }
        }

        private void ApplyInlineMuteIcon()
        {
            if (_npVolume?.MuteIcon is not { } icon) return;
            bool inline = InlineControls;
            if (inline && icon.Data == Icons.Volume) icon.Data = Icons.VolumeLow;
            else if (!inline && icon.Data == Icons.VolumeLow) icon.Data = Icons.Volume;
        }

        private static void LayoutPositionRow(Grid row, Control slider, Control elapsed, Control total, bool inline)
        {
            row.RowDefinitions = new RowDefinitions(inline ? "Auto,Auto" : "Auto");
            Grid.SetRow(slider, 0);
            Grid.SetColumn(slider, inline ? 0 : 1);
            Grid.SetColumnSpan(slider, inline ? 3 : 1);
            Grid.SetRow(elapsed, inline ? 1 : 0);
            Grid.SetRow(total, inline ? 1 : 0);
            slider.Margin = inline ? new Thickness(0) : new Thickness(8, 0);
            elapsed.Margin = total.Margin = inline ? new Thickness(0, 4, 0, 0) : new Thickness(0);
        }
    }
}
