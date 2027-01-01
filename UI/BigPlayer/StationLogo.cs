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
        private const double StationLogoUnderSnapshot = 8 + SnapshotHeight / 2 + 24;
        private readonly Image _npStationLogoImage = new() { Stretch = Stretch.Uniform };
        private readonly Border _npStationLogo = new()
        {
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, ClipToBounds = true,
            IsHitTestVisible = false, IsVisible = false
        };
        private string _npStationLogoUrl = string.Empty;
        private Bitmap? _npStationLogoBitmap;
        private int _npStationLogoVersion;
        private double _npStationLogoInset;

        private Control WithStationLogo(Control cover)
        {
            _npStationLogo.Child = _npStationLogoImage;
            var layer = new Grid { Children = { cover, _npStationLogo } };
            layer.SizeChanged += (_, e) =>
            {
                double size = Math.Round(e.NewSize.Width * StationLogoShare);
                _npStationLogoInset = Math.Round(e.NewSize.Width * StationLogoInset);
                _npStationLogo.Width = _npStationLogo.Height = size;
                _npStationLogo.CornerRadius = new CornerRadius(Math.Max(2, size * 0.08));
                PlaceStationLogo();
            };
            return layer;
        }

        private void PlaceStationLogo()
        {
            double inset = _npStationLogoInset;
            double top = _npSnapshot?.IsVisible == true ? StationLogoUnderSnapshot : inset;
            _npStationLogo.Margin = new Thickness(inset, top, inset, inset);
        }

        private Task SetNowPlayingStationLogo(bool show)
        {
            _owner.NowPlayingStationLogo = show;
            if (_npIp is { } ip && _statuses.TryGetValue(ip, out var status))
                UpdateStationLogo(_owner.WithOnlineArtwork(_owner.WithComputerPlayback(ip, status)));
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
