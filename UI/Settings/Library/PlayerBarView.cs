using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed class PlayerBar
        {
            public ArtworkView Art { get; } = new();
            public TextBlock Title { get; } = new ScrollingText { FontWeight = FontWeight.SemiBold };
            public TextBlock Artist { get; } = new ScrollingText { Classes = { "muted", "small" } }.HideWhenEmpty();
            public TextBlock ArtistSource { get; } = new ScrollingText();
            private string _device = string.Empty;

            public string Device
            {
                get => _device;
                set
                {
                    if (_device == value) return;
                    _device = value;
                    ComposeArtist();
                }
            }

            private void ComposeArtist()
            {
                string artist = ArtistSource.Text ?? string.Empty;
                string device = _device.Length > 0 ? Loc.F("on {0}", _device) : string.Empty;
                Artist.Text = string.Join("  ·  ", new[] { artist, device }.Where(t => t.Length > 0));
            }
            public TextBlock Quality { get; } = new();
            public PlayingIndicator Playing { get; } = new() { Foreground = Palette.AccentText, IsVisible = false };
            public StackPanel Extras { get; } = new() { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            public StackPanel Buttons { get; }
            public Button Shuffle { get; }
            public PathIcon ShuffleIcon { get; }
            public Button Previous { get; }
            public Button PlayPause { get; }
            public PathIcon PlayPauseIcon { get; }
            public Button Next { get; }
            public Button Repeat { get; }
            public PathIcon RepeatIcon { get; }
            public Button Queue { get; }
            public Grid PositionRow { get; }
            public LevelSlider Position { get; }
            public TextBlock Elapsed { get; }
            public TextBlock Total { get; }
            public StackPanel Volumes { get; } = new() { Orientation = Orientation.Horizontal, Spacing = 12 };
            public Control Root { get; }

            private readonly WiimController _owner;

            public PlayerBar(WiimController owner, Func<int, Task> seek)
            {
                _owner = owner;
                (Shuffle, ShuffleIcon) = BarButton(Icons.Shuffle, "Shuffle");
                (Previous, _) = BarButton(Icons.Previous, "Previous");
                (PlayPause, PlayPauseIcon) = BarPlayButton();
                (Next, _) = BarButton(Icons.Next, "Next");
                (Repeat, RepeatIcon) = BarButton(Icons.Repeat, "Repeat");
                (Queue, _) = BarButton(Icons.Queue, "Up next");
                PositionRow = BuildPositionRow(owner, seek, out var position, out var elapsed, out var total);
                Position = position;
                Elapsed = elapsed;
                Total = total;
                Buttons = new StackPanel { Children = { Shuffle, Previous, PlayPause, Next, Repeat, Queue } };
                var controls = new StackPanel { Children = { Extras, Buttons } };
                Buttons.Orientation = Orientation.Horizontal;
                Buttons.Spacing = BarButtonSpacing;
                Root = PlayerBarLayout(Art, Title, LineWithQuality(Artist, Quality, Playing), controls, PositionRow, Volumes);
                ArtistSource.PropertyChanged += (_, e) =>
                {
                    if (e.Property == TextBlock.TextProperty) ComposeArtist();
                };
            }

            public NowPlayingControls AsNowPlaying() => new(Art, Title, ArtistSource, Quality, Playing, PlayPause, PlayPauseIcon, Previous, Next,
                Shuffle, ShuffleIcon, Repeat, RepeatIcon, PositionRow, Position, Elapsed, Total);

            public void ShowPlaying(bool playing, bool active = true)
            {
                Icons.SetPlayPause(PlayPauseIcon, playing);
                Playing.IsVisible = playing && active;
            }

            public void ShowShuffle(bool on)
            {
                SetActive(ShuffleIcon, on);
                ToolTip.SetTip(Shuffle, on ? "Shuffle is on" : "Shuffle is off");
            }

            public void ShowRepeat(int mode)
            {
                SetActive(RepeatIcon, mode > 0);
                RepeatIcon.Data = mode == 1 ? Icons.RepeatOnce : Icons.Repeat;
                ToolTip.SetTip(Repeat, mode switch { 1 => "Repeat one", 2 => "Repeat all", _ => "Repeat is off" });
            }

            public void ShowProgress(int positionMs, int durationMs)
            {
                PositionRow.IsVisible = durationMs > 0;
                if (durationMs <= 0) return;
                int max = Math.Max(1, durationMs / 1000);
                if (Position.Maximum != max) Position.Maximum = max;
                Total.Text = FormatTime(max);
                if (Position.IsDragging) return;
                int seconds = Math.Clamp(positionMs / 1000, 0, max);
                Position.Value = seconds;
                Elapsed.Text = _owner.ElapsedText(seconds, max);
            }
        }
    }
}
