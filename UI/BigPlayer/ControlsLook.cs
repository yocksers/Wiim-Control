using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const int GalleryShadow = 128;
        private bool _npSeekable;

        private bool NpTimed => _npSeekable && NpControlsShown;

        private void ShowPositionRow(NowPlayingControls c, bool timed)
        {
            if (ReferenceEquals(c, _npControls))
            {
                bool changed = timed != _npSeekable;
                _npSeekable = timed;
                c.PositionRow.IsVisible = NpTimed && _owner.NowPlayingSeekBar;
                if (changed) UpdateTapePacks();
            }
            else c.PositionRow.IsVisible = timed && (!ReferenceEquals(c, _npBarControls) || _owner.NowPlayingSeekBar);
        }

        private Task SetSeekBar(bool shown)
        {
            _owner.NowPlayingSeekBar = shown;
            ApplyNowPlayingControls();
            return Task.CompletedTask;
        }

        private Task SetVolumeBar(bool shown)
        {
            _owner.NowPlayingVolumeBar = shown;
            ApplyNowPlayingControls();
            return Task.CompletedTask;
        }

        private Task SetWhiteBars(bool white)
        {
            _owner.NowPlayingWhiteBars = white;
            ApplyBarColors();
            return Task.CompletedTask;
        }

        private void ApplyBarColors()
        {
            IBrush? fill = _owner.NowPlayingWhiteBars ? Brushes.White : null;
            foreach (var slider in new[] { _npControls?.Position, _npVolume?.Slider, _npBarControls?.Position, _npBarVolume?.Slider })
                if (slider != null) slider.FillBrush = fill;
            if (_npBarVolume?.Slider.Parent is Control row) row.IsVisible = _owner.NowPlayingVolumeBar;
        }

        private void ApplyControlsTransparency()
        {
            double shown = 1 - _owner.NowPlayingControlsTransparency / 100.0;
            foreach (var part in new Control?[]
                     {
                         _npParts?.ButtonBar, _npParts?.PositionRow, _npParts?.VolumeRow, _npBigButtonBar, _npBigPrevious, _npBigNext,
                         _npPixelButtons, _npPixelVolume, _npPixelProgress, _npNixieButtons, _npNixieVolume, _npNixieSeek, _npPlayerBar
                     })
                if (part != null) part.Opacity = shown;
            bool over = NpControlsShown;
            bool onArtwork = over && !(_owner.NowPlayingControlsUnder && CanPlaceControlsUnder(NpStyle));
            if (_npControlCard?.Background is Brush gradient) gradient.Opacity = onArtwork ? shown : 1;
            double panel = over ? shown : 1;
            foreach (var card in new[] { _npGalleryCard, _npGlanceGlass, _npAmbientControls })
            {
                if (card.Background is Brush background) background.Opacity = panel;
                if (card.BorderBrush is Brush edge) edge.Opacity = panel;
            }
            _npGalleryCard.BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 18, Blur = 50, Color = Color.FromArgb((byte)(GalleryShadow * panel), 0, 0, 0) });
        }
    }
}
