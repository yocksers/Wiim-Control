using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace WiimControl;

sealed class FrameTimer
{
    private static readonly TimeSpan Fallback = TimeSpan.FromMilliseconds(16);
    private const double FrameSlack = 0.004;
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private int _generation;
    private double _lastTick = double.NegativeInfinity;

    public static int CappedFps { get; set; }

    public static double CappedFrame => CappedFps > 0 ? 1.0 / CappedFps : 0;

    public Visual? Host { get; set; }
    public bool Capped { get; init; }
    public bool IsEnabled { get; private set; }
    public event EventHandler? Tick;

    public void Start()
    {
        if (IsEnabled) return;
        IsEnabled = true;
        Request(++_generation);
    }

    public void Stop() => IsEnabled = false;

    private void Request(int generation)
    {
        if (Host != null && TopLevel.GetTopLevel(Host) is { } top) top.RequestAnimationFrame(_ => Next(generation));
        else DispatcherTimer.RunOnce(() => Next(generation), Fallback);
    }

    private void Next(int generation)
    {
        if (!IsEnabled || generation != _generation) return;
        double now = Clock.Elapsed.TotalSeconds;
        if (Capped && now - _lastTick < CappedFrame - FrameSlack)
        {
            Request(generation);
            return;
        }
        _lastTick = now;
        Tick?.Invoke(this, EventArgs.Empty);
        if (IsEnabled && generation == _generation) Request(generation);
    }
}
