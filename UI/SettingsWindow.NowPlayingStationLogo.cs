using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double StationLogoShare = 0.17;
        private const double StationLogoInset = 0.03;
        private static readonly IBrush StationLogoBackdrop = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0));
        private readonly Image _npStationLogoImage = new() { Stretch = Stretch.Uniform };
        private readonly Border _npStationLogo = new()
        {
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, ClipToBounds = true,
            Background = StationLogoBackdrop, IsHitTestVisible = false, IsVisible = false
        };
        private string _npStationLogoUrl = string.Empty;
        private Bitmap? _npStationLogoBitmap;
        private int _npStationLogoVersion;

        private Control WithStationLogo(Control cover)
        {
            _npStationLogo.Child = _npStationLogoImage;
            var layer = new Grid { Children = { cover, _npStationLogo } };
            layer.SizeChanged += (_, e) =>
            {
                double size = Math.Round(e.NewSize.Width * StationLogoShare), inset = Math.Round(e.NewSize.Width * StationLogoInset);
                _npStationLogo.Width = _npStationLogo.Height = size;
                _npStationLogo.Margin = new Thickness(inset);
                _npStationLogo.CornerRadius = new CornerRadius(Math.Max(2, size * 0.08));
            };
            return layer;
        }

        private Task SetNowPlayingStationLogo(bool show)
        {
            _owner.NowPlayingStationLogo = show;
            if (_npIp is { } ip && _statuses.TryGetValue(ip, out var status))
                UpdateStationLogo(_owner.WithOnlineArtwork(_owner.WithComputerPlayback(status)));
            else UpdateStationLogo(null);
            return Task.CompletedTask;
        }

        private void UpdateStationLogo(DeviceStatus? status)
        {
            string url = _owner.NowPlayingStationLogo && status != null ? status.StationLogo : string.Empty;
            if (url == _npStationLogoUrl) return;
            _npStationLogoUrl = url;
            int version = ++_npStationLogoVersion;
            if (url.Length == 0)
            {
                ShowStationLogo(null);
                return;
            }
            _ = LoadStationLogoAsync(url, version);
        }

        private async Task LoadStationLogoAsync(string url, int version)
        {
            var bitmap = await _owner.LoadThumbnailAsync(url, 256, () => version == _npStationLogoVersion);
            if (version != _npStationLogoVersion)
            {
                bitmap?.Dispose();
                return;
            }
            ShowStationLogo(bitmap);
        }

        private void ShowStationLogo(Bitmap? bitmap)
        {
            var old = _npStationLogoBitmap;
            _npStationLogoBitmap = bitmap;
            _npStationLogoImage.Source = bitmap;
            _npStationLogo.IsVisible = bitmap != null;
            old?.Dispose();
        }
    }
}
