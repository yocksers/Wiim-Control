using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WiimControl;

sealed partial class WiimController
{
    internal readonly record struct DevelopStep(double Old, double Pale, double Full);

    internal static DevelopStep DevelopAt(double progress)
    {
        static double Part(double p, double start, double end)
        {
            double part = Math.Clamp((p - start) / (end - start), 0, 1);
            return part * part * (3 - 2 * part);
        }
        return new DevelopStep(1 - Part(progress, 0, 0.12), Part(progress, 0.08, 0.5), Part(progress, 0.3, 1));
    }

    private sealed partial class SettingsWindow
    {
        private const double DevelopSeconds = 2;
        private const double DevelopTextAt = 0.12;

        private readonly Image _npDevelopPale = new() { Stretch = Stretch.UniformToFill, Opacity = 0 };
        private readonly Panel _npDevelopLayer = new()
        {
            IsVisible = false, IsHitTestVisible = false,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#34474A"), 0), new GradientStop(Color.Parse("#263437"), 1) }
            }
        };
        private bool _npDevelop;
        private int _npDevelopVersion;

        private Panel BuildDevelopLayer()
        {
            _npDevelopLayer.Children.Add(_npDevelopPale);
            return _npDevelopLayer;
        }

        private bool ShouldDevelop(object? previous, Bitmap? bitmap) =>
            bitmap != null && NpStyle == NowPlayingStyle.Polaroid && _npOverlay.IsVisible && !(previous is Bitmap before && LooksAlike(before, bitmap));

        private void StartDevelop(Bitmap bitmap)
        {
            StopDevelop();
            _npDevelop = true;
            _npDevelopLayer.IsVisible = true;
            _ = LoadDevelopPaleAsync(bitmap, _npDevelopVersion);
        }

        private async Task LoadDevelopPaleAsync(Bitmap bitmap, int version)
        {
            var pale = await Task.Run(() => PalePhoto(bitmap));
            if (pale == null) return;
            if (version == _npDevelopVersion) _npDevelopPale.Source = pale;
            else pale.Dispose();
        }

        private void ApplyDevelop(double progress)
        {
            var step = DevelopAt(progress);
            _npCoverOld.Opacity = _npFadeFromEmpty ? 0 : step.Old;
            foreach (var (_, faded) in _npArtShapes) faded.Opacity = _npCoverOld.Opacity;
            BlendBackdrops(_npBackdropOld.Source == null ? 0 : 1 - Ease(progress));
            _npDevelopPale.Opacity = step.Pale;
            _npCover.Opacity = step.Full;
        }

        private void StopDevelop()
        {
            _npDevelopVersion++;
            _npDevelop = false;
            _npDevelopLayer.IsVisible = false;
            _npDevelopPale.Opacity = 0;
            if (_npDevelopPale.Source is not Bitmap pale) return;
            _npDevelopPale.Source = null;
            _owner.DisposeWhenUnused([pale]);
        }
    }
}
