using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class RadioPage
        {
            private static readonly string[] StreamSchemes = ["http", "https", "rtsp", "mms", "rtmp"];
            private readonly TextBox _txtStreamUrl = new() { PlaceholderText = "Stream address, for example https://example.com/live.mp3", Width = 380 };
            private readonly TextBox _txtStreamName = new() { PlaceholderText = "Name (optional)", Width = 380 };

            private readonly Flyout _streamPopup = new() { Placement = PlacementMode.BottomEdgeAlignedRight };

            private Button BuildStreamButton()
            {
                var play = Pill("Play", accent: true);
                var save = Pill("☆  Save to Favourites");
                ToolTip.SetTip(_txtStreamUrl, "A web address of an internet radio stream, a playlist (.m3u, .pls) or an audio file");
                ToolTip.SetTip(save, "Keep this stream in Favourites with the name you entered");
                ToolTip.SetTip(play, "Play any internet stream on the device by its address, like Open Network Stream in the WiiM Home app");
                play.Click += async (_, _) => await PlayStreamAsync();
                save.Click += async (_, _) => await SaveStreamAsync();
                _txtStreamUrl.KeyDown += async (_, e) =>
                {
                    if (e.Key != Key.Enter) return;
                    e.Handled = true;
                    await PlayStreamAsync();
                };
                var popup = window.ScaledPopup(new StackPanel
                {
                    Spacing = 10, Margin = new Thickness(4, 6),
                    Children =
                    {
                        new TextBlock { Text = "Network stream", Classes = { "heading" } },
                        _txtStreamUrl, _txtStreamName,
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { play, save } }
                    }
                });
                _streamPopup.Content = popup;
                _streamPopup.Opening += (_, _) => popup.Scale = window._scale;
                _streamPopup.Opened += (_, _) => _txtStreamUrl.Focus();
                var button = PlusPill("Add stream");
                button.Flyout = _streamPopup;
                ToolTip.SetTip(button, "Play or save an internet stream by its address");
                return button;
            }

            private async Task<RadioStation?> StreamFromFieldsAsync()
            {
                string url = _txtStreamUrl.Text?.Trim() ?? string.Empty;
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !StreamSchemes.Contains(uri.Scheme.ToLowerInvariant()))
                {
                    await Dialogs.MessageAsync(window, "Please enter a full stream address that starts with http:// or https://.", window._scale);
                    return null;
                }
                string name = _txtStreamName.Text?.Trim() is { Length: > 0 } given ? given : uri.Host;
                return new RadioStation(name, uri.ToString(), string.Empty, "Network stream");
            }

            private async Task PlayStreamAsync()
            {
                if (await StreamFromFieldsAsync() is not { } station) return;
                _streamPopup.Hide();
                await PlayStationAsync(station);
            }

            private async Task SaveStreamAsync()
            {
                if (await StreamFromFieldsAsync() is not { } station) return;
                if (window._owner.IsRadioFavorite(station))
                {
                    await Dialogs.MessageAsync(window, "This stream is already in Favourites.", window._scale);
                    return;
                }
                _streamPopup.Hide();
                window._owner.SetRadioFavorite(station, true);
                _lblRadioStatus.Text = $"Saved {station.Name} to Favourites";
                if (_radioCategory == RadioFavorites) await ShowRadioCategoryAsync(RadioFavorites);
            }
        }
    }
}
