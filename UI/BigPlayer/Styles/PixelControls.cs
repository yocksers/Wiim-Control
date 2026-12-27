using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double PixelButtonIcon = 36;
        private const int PixelVolumeStep = 100 / PixelBlocks;
        private const double PixelMuteSize = 44;
        private const double PixelMuteOverhang = 8;
        private const double PixelMuteGap = 6;
        private const double PixelVolumeIndent = PixelMuteSize - PixelMuteOverhang + PixelMuteGap;
        private static readonly IBrush PixelButtonIdle = new SolidColorBrush(Color.FromRgb(225, 225, 225));
        private static readonly IBrush PixelButtonOff = new SolidColorBrush(Color.FromRgb(120, 120, 130));

        private static readonly StreamGeometry PixelPlay = PixelIcon("XX.......", "XXXX.....", "XXXXXX...", "XXXXXXXX.", "XXXXXXXXX", "XXXXXXXX.", "XXXXXX...", "XXXX.....", "XX.......");
        private static readonly StreamGeometry PixelPause = PixelIcon("XXX...XXX", "XXX...XXX", "XXX...XXX", "XXX...XXX", "XXX...XXX", "XXX...XXX", "XXX...XXX", "XXX...XXX", "XXX...XXX");
        private static readonly StreamGeometry PixelPrevious = PixelIcon("XX.....XX", "XX....XXX", "XX...XXXX", "XX..XXXXX", "XX.XXXXXX", "XX..XXXXX", "XX...XXXX", "XX....XXX", "XX.....XX");
        private static readonly StreamGeometry PixelNext = PixelIcon("XX.....XX", "XXX....XX", "XXXX...XX", "XXXXX..XX", "XXXXXX.XX", "XXXXX..XX", "XXXX...XX", "XXX....XX", "XX.....XX");
        private static readonly StreamGeometry PixelShuffle = PixelIcon(".......X.", "XX....XXX", "..X..X.X.", "...XX....", "...XX....", "..X..X.X.", "XX....XXX", ".......X.", ".........");
        private static readonly StreamGeometry PixelRepeat = PixelIcon("..X......", ".XXXXXXX.", "X.X....X.", "X......X.", "X......X.", "X......X.", ".X....X.X", ".XXXXXXX.", "......X..");
        private static readonly StreamGeometry PixelSpeaker = PixelIcon("....X....", "...XX..X.", "XXXXX...X", "XXXXX.X.X", "XXXXX.X.X", "XXXXX...X", "...XX..X.", "....X....", ".........");
        private static readonly StreamGeometry PixelMuted = PixelIcon("....X....", "...XX....", "XXXXX.X.X", "XXXXX..X.", "XXXXX.X.X", "XXXXX....", "...XX....", "....X....", ".........");

        private readonly Rectangle[] _npPixelVolumeBlocks = new Rectangle[PixelBlocks];
        private readonly TextBlock _npPixelVolumeValue = PixelText(18, PixelArtistBrush);
        private readonly PathIcon _npPixelPlayIcon = PixelButtonGlyph(PixelPlay);
        private readonly PathIcon _npPixelShuffleIcon = PixelButtonGlyph(PixelShuffle);
        private readonly PathIcon _npPixelRepeatIcon = PixelButtonGlyph(PixelRepeat);
        private readonly PathIcon _npPixelMuteIcon = PixelButtonGlyph(PixelSpeaker);
        private StackPanel? _npPixelButtons;
        private Grid? _npPixelVolume;
        private bool _npPixelSeeking;
        private string _npPixelVolumeShown = string.Empty;

        private static StreamGeometry PixelIcon(params string[] rows)
        {
            var path = new StringBuilder();
            for (int y = 0; y < rows.Length; y++)
                for (int x = 0; x < rows[y].Length; x++)
                    if (rows[y][x] == 'X') path.Append(CultureInfo.InvariantCulture, $"M{x},{y}h1v1h-1z");
            return StreamGeometry.Parse(path.ToString());
        }

        private static PathIcon PixelButtonGlyph(StreamGeometry data) => new()
        {
            Data = data, Width = PixelButtonIcon, Height = PixelButtonIcon, Foreground = PixelButtonIdle
        };

        private Button PixelButton(PathIcon icon, string tip, Func<string, Task> action)
        {
            var button = new Button
            {
                Content = icon, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
                Width = PixelButtonIcon + 24, Height = PixelButtonIcon + 24, Cursor = new Cursor(StandardCursorType.Hand),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
            };
            ToolTip.SetTip(button, tip);
            button.Click += async (_, _) =>
            {
                if (_npIp is not { } ip || await RefuseLockedAsync(ip)) return;
                await action(ip);
            };
            return button;
        }

        private Control BuildPixelButtons()
        {
            _npPixelButtons = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 10,
                Children =
                {
                    PixelButton(_npPixelShuffleIcon, "Shuffle", ToggleShuffleAsync),
                    PixelButton(PixelButtonGlyph(PixelPrevious), "Previous", ip => TransportAsync(ip, "prev")),
                    PixelButton(_npPixelPlayIcon, "Play or pause", ip => TransportAsync(ip, "onepause")),
                    PixelButton(PixelButtonGlyph(PixelNext), "Next", ip => TransportAsync(ip, "next")),
                    PixelButton(_npPixelRepeatIcon, "Repeat", CycleRepeatAsync)
                },
                Margin = new Thickness(-12, 0, 0, 0)
            };
            return _npPixelButtons;
        }

        private Control BuildPixelVolume()
        {
            var mute = PixelButton(_npPixelMuteIcon, "Mute", ToggleDeviceMuteAsync);
            _npPixelMuteIcon.Width = _npPixelMuteIcon.Height = 28;
            mute.Width = mute.Height = PixelMuteSize;
            mute.Margin = new Thickness(-PixelMuteOverhang, 0, PixelMuteGap, 0);
            var blocks = PixelBlockRow(_npPixelVolumeBlocks, SetPixelVolume);
            ToolTip.SetTip(blocks, "Click or drag to set the volume");
            _npPixelVolumeValue.Margin = new Thickness(14, 0, 0, 0);
            _npPixelVolumeValue.VerticalAlignment = VerticalAlignment.Center;
            _npPixelVolume = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto"), Margin = new Thickness(0, 14, 0, 0) };
            _npPixelVolume.Children.Add(mute);
            Grid.SetColumn(blocks, 1);
            _npPixelVolume.Children.Add(blocks);
            Grid.SetColumn(_npPixelVolumeValue, 2);
            _npPixelVolume.Children.Add(_npPixelVolumeValue);
            return _npPixelVolume;
        }

        private static Border PixelBlockRow(Rectangle[] blocks, Action<double, bool> pick)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = PixelBlockGap };
            for (int i = 0; i < blocks.Length; i++)
            {
                blocks[i] = new Rectangle { Width = PixelBlock, Height = PixelBlock, Fill = PixelBlockOff };
                row.Children.Add(blocks[i]);
            }
            var hit = new Border { Background = Brushes.Transparent, Child = row, Cursor = new Cursor(StandardCursorType.Hand), Padding = new Thickness(0, 6) };
            HookDrag(hit, row, pick);
            return hit;
        }

        private static void HookDrag(Border hit, Control row, Action<double, bool> pick)
        {
            double Fraction(PointerEventArgs e) => Math.Clamp(e.GetPosition(row).X / Math.Max(1, row.Bounds.Width), 0, 1);
            bool dragging = false;
            hit.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(hit).Properties.IsLeftButtonPressed) return;
                dragging = true;
                e.Pointer.Capture(hit);
                e.Handled = true;
                pick(Fraction(e), false);
            };
            hit.PointerMoved += (_, e) =>
            {
                if (dragging) pick(Fraction(e), false);
            };
            hit.PointerReleased += (_, e) =>
            {
                if (!dragging) return;
                dragging = false;
                e.Pointer.Capture(null);
                pick(Fraction(e), true);
            };
            hit.PointerCaptureLost += (_, _) => dragging = false;
        }

        private void SeekPixel(double fraction, bool done)
        {
            if (_npControls is not { } c || c.Position.Maximum <= 0 || _npIp is not { } ip) return;
            int seconds = (int)Math.Round(fraction * c.Position.Maximum);
            _npPixelSeeking = !done;
            int lit = (int)Math.Round(PixelBlocks * fraction);
            for (int i = 0; i < PixelBlocks; i++) _npPixelBlocks[i].Fill = i < lit ? _npPixelAccent : PixelBlockOff;
            _npPixelElapsed.Text = _owner.ElapsedText(seconds, c.Position.Maximum);
            if (!done) return;
            c.Position.Value = seconds;
            _ = SeekAsync(ip, seconds);
        }

        private void SetPixelVolume(double fraction, bool done)
        {
            if (_npVolume is not { } volume) return;
            int value = Math.Clamp((int)Math.Round(fraction * 100), 0, 100);
            if (volume.Slider.Value != value) volume.Slider.Value = value;
            UpdatePixelVolume(force: true);
        }

        private void UpdatePixelVolume(bool force = false)
        {
            if (!_npPixel.IsVisible || _npVolume is not { } volume || _npIp is not { } ip) return;
            int value = volume.Slider.Value;
            bool muted = _volumes.TryGetValue(TargetOf(ip), out var level) && level.Muted;
            string shown = $"{value}|{muted}";
            if (!force && shown == _npPixelVolumeShown) return;
            _npPixelVolumeShown = shown;
            int lit = (int)Math.Ceiling(value / (double)PixelVolumeStep);
            for (int i = 0; i < PixelBlocks; i++)
            {
                _npPixelVolumeBlocks[i].Fill = i >= lit ? PixelBlockOff : muted ? PixelButtonOff : PixelArtistBrush;
            }
            _npPixelVolumeValue.Text = value.ToString(CultureInfo.InvariantCulture);
            _npPixelMuteIcon.Data = muted ? PixelMuted : PixelSpeaker;
            _npPixelMuteIcon.Foreground = muted ? _npPixelAccent : PixelButtonIdle;
        }

        private void UpdatePixelButtons(DeviceStatus status)
        {
            _npPixelPlayIcon.Data = status.IsPlaying ? PixelPause : PixelPlay;
            var (shuffle, repeat) = ParseLoop(status.Loop);
            _npPixelShuffleIcon.Foreground = shuffle ? _npPixelAccent : PixelButtonOff;
            _npPixelRepeatIcon.Foreground = repeat != 0 ? _npPixelAccent : PixelButtonOff;
            ToolTip.SetTip(_npPixelRepeatIcon.Parent as Control ?? _npPixelRepeatIcon, repeat switch { 1 => "Repeat one", 2 => "Repeat all", _ => "Repeat" });
        }

        private void ApplyPixelControls()
        {
            bool shown = NpControlsShown;
            if (_npPixelButtons != null) _npPixelButtons.IsVisible = shown;
            if (_npPixelVolume != null) _npPixelVolume.IsVisible = shown && _owner.NowPlayingVolumeBar;
            if (!shown) _npPixelProgress.IsVisible = false;
            else UpdatePixelProgress();
        }
    }
}
