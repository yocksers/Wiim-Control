using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private readonly DispatcherTimer _idleTimer = new() { Interval = TimeSpan.FromSeconds(1) };
        private DateTime _lastInput = DateTime.UtcNow;
        private PixelPoint? _lastPointer;
        private bool _npFromIdle;
        private readonly List<Action> _idleButtonUpdates = [];
        private const double ControlsSafeMargin = 36;
        private readonly List<Func<string?>> _idlePlayerDevices = [];

        private void HookIdleBigPlayer()
        {
            AddHandler(PointerMovedEvent, (_, e) => NotePointer(e), RoutingStrategies.Tunnel, handledEventsToo: true);
            AddHandler(PointerPressedEvent, (_, _) => NoteInput(), RoutingStrategies.Tunnel, handledEventsToo: true);
            AddHandler(PointerWheelChangedEvent, (_, _) => NoteInput(), RoutingStrategies.Tunnel, handledEventsToo: true);
            AddHandler(KeyDownEvent, (_, _) => NoteInput(), RoutingStrategies.Tunnel, handledEventsToo: true);
            AddHandler(PointerPressedEvent, ExitIdleBigPlayerOnPress, RoutingStrategies.Tunnel);
            _idleTimer.Tick += (_, _) => CheckIdle();
            Closed += (_, _) => _idleTimer.Stop();
            ApplyIdleTimer();
        }

        private void NoteInput() => _lastInput = DateTime.UtcNow;

        private void NotePointer(PointerEventArgs e)
        {
            var point = this.PointToScreen(e.GetPosition(this));
            if (_lastPointer is { } last && Math.Abs(point.X - last.X) < 3 && Math.Abs(point.Y - last.Y) < 3) return;
            _lastPointer = point;
            NoteInput();
        }

        private void ApplyIdleTimer()
        {
            NoteInput();
            if (_owner.IdleBigPlayerSeconds > 0) _idleTimer.Start();
            else _idleTimer.Stop();
        }

        private void CheckIdle()
        {
            int seconds = _owner.IdleBigPlayerSeconds;
            if (seconds <= 0 || _npIp != null || !IsVisible || (!IsActive && WindowState != WindowState.FullScreen) || WindowState == WindowState.Minimized)
            {
                NoteInput();
                return;
            }
            if (DateTime.UtcNow - _lastInput < TimeSpan.FromSeconds(seconds)) return;
            NoteInput();
            if (BigPlayerDevice() is not { } ip) return;
            ShowNowPlayingView(ip);
            SetNowPlayingFullScreen(true);
            _npFromIdle = true;
        }

        private void ExitIdleBigPlayerOnPress(object? sender, PointerPressedEventArgs e)
        {
            if (!_npFromIdle || _npWindow != null || !_npOverlay.IsVisible || e.Source is not Visual source) return;
            if (source != _npOverlay && !_npOverlay.IsVisualAncestorOf(source)) return;
            if (!IsBigPlayerBackground(source) || InControlsBox(e.GetPosition(_npOverlay))) return;
            e.Handled = true;
            HideNowPlayingView();
        }

        private bool IsBigPlayerBackground(Visual source) =>
            source == _npOverlay || source == _npBackdropLayer || source == _npBackdropGroup || source == _npBackdrop || source == _npBackdropFlow ||
            source == _npBackdropOld;

        private bool InControlsBox(Point point)
        {
            if (_npParts is not { } p) return false;
            Rect? box = null;
            foreach (var part in new Control[] { p.PositionRow, p.ButtonBar, p.Shuffle, p.Previous, p.PlayPause, p.Next, p.Repeat, p.VolumeRow })
            {
                if (!part.IsEffectivelyVisible || part.Bounds.Width <= 0 || part.Bounds.Height <= 0) continue;
                if (part.TransformToVisual(_npOverlay) is not { } matrix) continue;
                var rect = new Rect(part.Bounds.Size).TransformToAABB(matrix);
                box = box is { } b ? b.Union(rect) : rect;
            }
            return box is { } area && area.Inflate(ControlsSafeMargin).Contains(point);
        }

        private string? BigPlayerDevice() =>
            _idlePlayerDevices.Select(f => f()).FirstOrDefault(ip => ip != null) ?? (_owner._knownDevices.Any(d => d.Ip == _owner._deviceIp) ? _owner._deviceIp : null);

        private static string IdleChoiceName(int seconds) => seconds switch
        {
            0 => "Off",
            < 60 => $"{seconds} seconds",
            60 => "1 minute",
            _ => $"{seconds / 60} minutes"
        };

        private static string IdleChoiceShort(int seconds) => seconds switch { 0 => "Off", < 60 => $"{seconds} s", _ => $"{seconds / 60} min" };

        private Button IdleBigPlayerButton()
        {
            var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            var button = new Button
            {
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8,
                    Children = { new PathIcon { Data = Icons.Timer, Width = 16, Height = 16 }, text }
                }
            };
            button.Classes.Add("pill");
            void Apply()
            {
                int seconds = _owner.IdleBigPlayerSeconds;
                text.Text = IdleChoiceShort(seconds);
                ToolTip.SetTip(button, seconds == 0
                    ? "Open the big player in full screen when Wiim Control hasn't been touched for a while, like a screensaver"
                    : $"The big player opens in full screen when Wiim Control hasn't been touched for {IdleChoiceName(seconds).ToLowerInvariant()}");
            }
            Apply();
            _idleButtonUpdates.Add(Apply);
            button.Click += (_, _) =>
            {
                var choices = new List<DropdownChoice> { DropdownHeading("Big player in full screen when unused for") };
                foreach (int seconds in IdleBigPlayerChoices)
                {
                    int choice = seconds;
                    choices.Add(DropdownAction(IdleChoiceName(choice), () =>
                    {
                        _owner.IdleBigPlayerSeconds = choice;
                        ApplyIdleTimer();
                        foreach (var update in _idleButtonUpdates) update();
                        return Task.CompletedTask;
                    }, _owner.IdleBigPlayerSeconds == choice));
                }
                ShowDropdown(button, choices);
            };
            return button;
        }
    }
}
