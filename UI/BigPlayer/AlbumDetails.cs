using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double AlbumDetailsHeight = 240;
        private const double AlbumDetailsFontSize = 16;
        private const int MaxAlbumCreditRows = 5;
        private static readonly TimeSpan AlbumDetailsRetry = TimeSpan.FromSeconds(15);
        private static readonly TimeSpan AlbumDetailsFade = TimeSpan.FromMilliseconds(450);
        private static readonly TimeSpan AlbumDetailsWaitStep = TimeSpan.FromMilliseconds(200);
        private static readonly IBrush AlbumDetailsLine = new SolidColorBrush(Color.Parse("#C0FFFFFF"));
        private static readonly IBrush AlbumDetailsRole = new SolidColorBrush(Color.Parse("#90FFFFFF"));
        private static readonly IBrush AlbumDetailsNames = new SolidColorBrush(Color.Parse("#E0FFFFFF"));

        private readonly StackPanel _npAlbumRows = new();
        private static readonly Thickness AlbumDetailsBoxPadding = new(22, 14);
        private readonly Border _npAlbumBackdrop = new() { VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(18) };
        private Border? _npAlbumBox;
        private string _npAlbumKey = string.Empty;
        private DeviceStatus? _npAlbumStatus;
        private int _npAlbumVersion;

        private Border AlbumDetailsBox()
        {
            if (_npAlbumBox != null) return _npAlbumBox;
            _npAlbumBackdrop.Child = _npAlbumRows;
            _npAlbumBox = new Border
            {
                Height = AlbumDetailsHeight, Margin = new Thickness(0, 28, 0, 0), ClipToBounds = true, IsVisible = false, Opacity = 0,
                Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = AlbumDetailsFade }],
                Child = _npAlbumBackdrop
            };
            ApplyAlbumDetailsBackdrop();
            return _npAlbumBox;
        }

        private void ApplyAlbumDetailsBackdrop()
        {
            bool on = _owner.NowPlayingTextBackdrop;
            _npAlbumBackdrop.Background = on ? LyricsPanelBackground : null;
            _npAlbumBackdrop.Padding = on ? AlbumDetailsBoxPadding : default;
            if (_npAlbumBox != null) _npAlbumBox.Height = AlbumDetailsHeight + (on ? AlbumDetailsBoxPadding.Top + AlbumDetailsBoxPadding.Bottom : 0);
        }

        private bool AlbumDetailsWanted =>
            _owner.NowPlayingAlbumDetails && _owner.NowPlayingTextShown && IsSplit(NpStyle) && _npOverlay.IsVisible;

        private void UpdateAlbumDetailsTrack(DeviceStatus status)
        {
            _npAlbumStatus = status;
            if (AlbumDetailsWanted) LoadAlbumDetails(status);
        }

        private void RefreshAlbumDetails()
        {
            if (!_npOverlay.IsVisible) _npAlbumStatus = null;
            if (!AlbumDetailsWanted)
            {
                _npAlbumVersion++;
                _npAlbumKey = string.Empty;
                var box = AlbumDetailsBox();
                box.IsVisible = false;
                box.Opacity = 0;
                return;
            }
            if (_npAlbumStatus is { } status) LoadAlbumDetails(status);
        }

        private Task SetAlbumDetails(bool shown)
        {
            _owner.NowPlayingAlbumDetails = shown;
            RefreshAlbumDetails();
            return Task.CompletedTask;
        }

        private void LoadAlbumDetails(DeviceStatus status)
        {
            string key = $"{status.Title}\n{status.Artist}\n{status.Album}";
            if (key == _npAlbumKey) return;
            _npAlbumKey = key;
            int version = ++_npAlbumVersion;
            var box = AlbumDetailsBox();
            box.Opacity = 0;
            if (status.Title.Trim().Length == 0 || status.Artist.Trim().Length == 0 || status.Album.Trim().Length == 0)
            {
                box.IsVisible = false;
                return;
            }
            box.IsVisible = true;
            _ = FetchAlbumDetailsAsync(status, version);
        }

        private async Task FetchAlbumDetailsAsync(DeviceStatus status, int version)
        {
            for (int attempt = 0; ; attempt++)
            {
                var (details, failed) = await _owner.GetAlbumDetailsAsync(status.Title, status.Artist, status.Album);
                if (version != _npAlbumVersion) return;
                if (failed && attempt == 0)
                {
                    await Task.Delay(AlbumDetailsRetry);
                    if (version != _npAlbumVersion) return;
                    continue;
                }
                var box = AlbumDetailsBox();
                if (details == null)
                {
                    box.IsVisible = false;
                    return;
                }
                var held = DateTime.UtcNow;
                while (_npHeldText != null && DateTime.UtcNow - held < TextHoldLimit)
                {
                    await Task.Delay(AlbumDetailsWaitStep);
                    if (version != _npAlbumVersion) return;
                }
                ShowAlbumDetails(details);
                return;
            }
        }

        private void ShowAlbumDetails(AlbumDetails details)
        {
            _npAlbumRows.Children.Clear();
            if (!_owner.NowPlayingTextBackdrop)
                _npAlbumRows.Children.Add(new Rectangle { Height = 1, Fill = new SolidColorBrush(Color.Parse("#40FFFFFF")), Margin = new Thickness(0, 0, 0, 16) });
            foreach (string line in AlbumDetailLines(details))
                _npAlbumRows.Children.Add(new TextBlock
                {
                    Text = line, FontSize = AlbumDetailsFontSize, Foreground = AlbumDetailsLine,
                    TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 4)
                });
            if (details.Credits.Count > 0)
            {
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 14, 0, 0) };
                int row = 0;
                foreach (var credit in details.Credits.Take(MaxAlbumCreditRows))
                {
                    grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                    var role = new TextBlock
                    {
                        Text = credit.Role, FontSize = AlbumDetailsFontSize, Foreground = AlbumDetailsRole, Margin = new Thickness(0, 0, 18, 6)
                    };
                    var names = new ContentText
                    {
                        Text = credit.Names, FontSize = AlbumDetailsFontSize, Foreground = AlbumDetailsNames,
                        TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Left
                    };
                    if (credit.AllNames != credit.Names) ToolTip.SetTip(names, credit.AllNames);
                    Grid.SetRow(role, row);
                    Grid.SetRow(names, row);
                    Grid.SetColumn(names, 1);
                    grid.Children.Add(role);
                    grid.Children.Add(names);
                    row++;
                }
                _npAlbumRows.Children.Add(grid);
            }
            AlbumDetailsBox().Opacity = 1;
        }

        private static List<string> AlbumDetailLines(AlbumDetails details)
        {
            var lines = new List<string>();
            string first = string.Join(" · ", new[] { details.Year, details.Label }.Where(t => t.Length > 0));
            if (first.Length > 0) lines.Add(first);
            var second = new List<string>();
            if (details.Genres.Count > 0) second.Add(string.Join(", ", details.Genres));
            if (details.Track > 0)
            {
                string track = details.Tracks > 0 ? $"Track {details.Track} of {details.Tracks}" : $"Track {details.Track}";
                second.Add(details.Discs > 1 ? $"Disc {details.Disc}, {track.ToLowerInvariant()}" : track);
            }
            if (details.LengthMs > 0) second.Add(AlbumLength(details.LengthMs));
            if (second.Count > 0) lines.Add(string.Join(" · ", second));
            return lines;
        }

        private static string AlbumLength(int ms)
        {
            int minutes = (int)Math.Round(ms / 60000.0);
            return minutes >= 60 ? $"{minutes / 60} h {minutes % 60} min" : $"{Math.Max(minutes, 1)} min";
        }
    }
}
