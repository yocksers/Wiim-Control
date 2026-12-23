using Avalonia.Controls;
using Avalonia.Input;

namespace WiimControl;

sealed partial class WiimController
{
    private bool _timeRemaining;

    internal event Action? TimeDisplayChanged;

    internal bool TimeRemaining => _timeRemaining;

    internal static string ElapsedLabel(int seconds, int maximum, bool remaining) =>
        remaining && maximum > 0 ? "-" + FormatTime(Math.Max(0, maximum - Math.Clamp(seconds, 0, maximum))) : FormatTime(seconds);

    internal string ElapsedText(double seconds, double maximum) => ElapsedLabel((int)seconds, (int)maximum, _timeRemaining);

    internal void ToggleTimeRemaining()
    {
        _timeRemaining = !_timeRemaining;
        SaveConfig();
        TimeDisplayChanged?.Invoke();
    }

    internal void MakeTimeToggle(Control label, Action refresh)
    {
        label.Cursor = new Cursor(StandardCursorType.Hand);
        if (label is TextBlock text) text.Background ??= Avalonia.Media.Brushes.Transparent;
        ToolTip.SetTip(label, "Click to switch between time played and time remaining");
        label.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(label).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            ToggleTimeRemaining();
        };
        label.AttachedToVisualTree += (_, _) => TimeDisplayChanged += refresh;
        label.DetachedFromVisualTree += (_, _) => TimeDisplayChanged -= refresh;
    }
}
