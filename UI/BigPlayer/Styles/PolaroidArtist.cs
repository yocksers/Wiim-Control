using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double SnapshotPhoto = 190;
        private const double SnapshotBorder = 12;
        private const double SnapshotWidth = SnapshotPhoto + SnapshotBorder * 2;
        private const double SnapshotHeight = SnapshotPhoto + SnapshotBorder + 52;
        private const double SnapshotAngle = 8;
        private const int SnapshotPixels = 400;
        private const int CompareSize = 16;
        private const double SameCoverDifference = 14;

        private readonly Image _npSnapshotImage = new() { Width = SnapshotPhoto, Height = SnapshotPhoto, Stretch = Stretch.UniformToFill };
        private readonly TextBlock _npSnapshotName = new()
        {
            FontFamily = PolaroidHand, FontSize = 20, Foreground = PolaroidInk, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 8, 0, 0)
        };
        private Border? _npSnapshot;
        private Bitmap? _npSnapshotBitmap;
        private string _npSnapshotArtist = string.Empty;
        private object? _npSnapshotCover;
        private bool _npSnapshotSameAsCover;
        private int _npSnapshotVersion;

        private void BuildPolaroidSnapshot()
        {
            _npSnapshot = new Border
            {
                Width = SnapshotWidth, Height = SnapshotHeight, Background = PolaroidPaper, CornerRadius = new CornerRadius(2), IsVisible = false,
                IsHitTestVisible = false, BoxShadow = BoxShadows.Parse("0 8 20 0 #90000000"), RenderTransform = new RotateTransform(SnapshotAngle),
                Child = new StackPanel { Margin = new Thickness(SnapshotBorder), Children = { _npSnapshotImage, Loc.Keep(_npSnapshotName) } }
            };
            double right = PolaroidFrameLeft + PolaroidBorder + StageCover, top = PolaroidFrameTop + PolaroidBorder;
            _npStage.Children.Add(Place(_npSnapshot, right - 4 - SnapshotWidth / 2, top + 8 - SnapshotHeight / 2));
            _npSnapshot.PropertyChanged += (_, e) =>
            {
                if (e.Property == IsVisibleProperty) PlaceStationLogo();
            };
        }

        private Task SetPolaroidArtistPhoto(bool show)
        {
            _owner.PolaroidArtistPhoto = show;
            _npSnapshotArtist = string.Empty;
            if (show && _npIp is { } ip && _statuses.TryGetValue(ip, out var status)) UpdatePolaroidSnapshot(status);
            ApplyPolaroidSnapshot();
            return Task.CompletedTask;
        }

        private void UpdatePolaroidSnapshot(DeviceStatus status)
        {
            string artist = status.Artist.Trim();
            if (artist != _npSnapshotArtist)
            {
                _npSnapshotArtist = artist;
                int version = ++_npSnapshotVersion;
                SetSnapshotBitmap(null);
                if (artist.Length > 0 && _owner.PolaroidArtistPhoto) _ = LoadPolaroidSnapshotAsync(artist, version);
            }
            if (!ReferenceEquals(_npCover.Source, _npSnapshotCover))
            {
                _npSnapshotCover = _npCover.Source;
                CheckSnapshotAgainstCover();
            }
        }

        private async Task LoadPolaroidSnapshotAsync(string artist, int version)
        {
            string? url = await _owner.ArtistSnapshotUrlAsync(artist);
            if (version != _npSnapshotVersion || url is not { Length: > 0 }) return;
            var bitmap = await _owner.LoadThumbnailAsync(url, SnapshotPixels, () => version == _npSnapshotVersion);
            if (version != _npSnapshotVersion)
            {
                bitmap?.Dispose();
                return;
            }
            _npSnapshotName.Text = artist;
            SetSnapshotBitmap(bitmap);
        }

        private void SetSnapshotBitmap(Bitmap? bitmap)
        {
            var old = _npSnapshotBitmap;
            _npSnapshotBitmap = bitmap;
            _npSnapshotImage.Source = bitmap;
            old?.Dispose();
            CheckSnapshotAgainstCover();
        }

        private void CheckSnapshotAgainstCover()
        {
            _npSnapshotSameAsCover = _npSnapshotBitmap is { } photo && _npCover.Source is Bitmap cover && LooksAlike(photo, cover);
            ApplyPolaroidSnapshot();
        }

        private void ApplyPolaroidSnapshot()
        {
            if (_npSnapshot == null) return;
            _npSnapshot.IsVisible = NpStyle == NowPlayingStyle.Polaroid && _owner.PolaroidArtistPhoto && _npSnapshotBitmap != null && !_npSnapshotSameAsCover;
        }

        private static bool LooksAlike(Bitmap a, Bitmap b)
        {
            try
            {
                var x = Thumbprint(a);
                var y = Thumbprint(b);
                double total = 0;
                for (int i = 0; i < x.Length; i++) total += Math.Abs(x[i] - y[i]);
                return total / x.Length < SameCoverDifference;
            }
            catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
            {
                return false;
            }
        }

        private static double[] Thumbprint(Bitmap bitmap)
        {
            using var small = bitmap.CreateScaledBitmap(new PixelSize(CompareSize, CompareSize), BitmapInterpolationMode.MediumQuality);
            var pixels = new byte[CompareSize * CompareSize * 4];
            var handle = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                small.CopyPixels(new PixelRect(0, 0, CompareSize, CompareSize), handle.AddrOfPinnedObject(), pixels.Length, CompareSize * 4);
            }
            finally
            {
                handle.Free();
            }
            var print = new double[CompareSize * CompareSize];
            for (int i = 0; i < print.Length; i++) print[i] = pixels[i * 4] * 0.114 + pixels[i * 4 + 1] * 0.587 + pixels[i * 4 + 2] * 0.299;
            return print;
        }
    }
}
