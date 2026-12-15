using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace WiimControl;

sealed class AnalogClock : Control
{
    private static readonly IBrush Face = new SolidColorBrush(Color.FromArgb(0xD9, 0x22, 0x22, 0x22));
    private static readonly IPen Rim = new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), 2);
    private static readonly IBrush Ink = Brushes.White;
    private static readonly IBrush Faint = new SolidColorBrush(Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF));
    private static readonly IBrush Second = new SolidColorBrush(Color.Parse("#A4A4FF"));
    private static readonly BoxShadows Shadow = BoxShadows.Parse("0 12 36 0 #A0000000");
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };

    public AnalogClock(double size = 260)
    {
        Width = Height = size;
        _tick.Tick += (_, _) => InvalidateVisual();
        DetachedFromVisualTree += (_, _) => Running = false;
    }

    public bool Running
    {
        get => _tick.IsEnabled;
        set
        {
            if (value == _tick.IsEnabled) return;
            if (value)
            {
                InvalidateVisual();
                _tick.Start();
            }
            else _tick.Stop();
        }
    }

    public override void Render(DrawingContext context)
    {
        double size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0) return;
        var centre = new Point(Bounds.Width / 2, Bounds.Height / 2);
        double radius = size / 2;
        context.DrawRectangle(Face, Rim, new RoundedRect(new Rect(centre.X - radius, centre.Y - radius, size, size), radius), Shadow);

        for (int mark = 0; mark < 60; mark++)
        {
            bool hour = mark % 5 == 0;
            bool quarter = mark % 15 == 0;
            double outer = radius * 0.9, inner = radius * (quarter ? 0.74 : hour ? 0.78 : 0.85);
            var pen = new Pen(hour ? Ink : Faint, radius * (quarter ? 0.035 : hour ? 0.025 : 0.01), lineCap: PenLineCap.Round);
            context.DrawLine(pen, Polar(centre, inner, mark * 6), Polar(centre, outer, mark * 6));
        }

        var now = DateTime.Now;
        double seconds = now.Second;
        double minutes = now.Minute + seconds / 60;
        double hours = now.Hour % 12 + minutes / 60;
        Hand(context, centre, hours * 30, radius * 0.5, radius * 0.06, Ink);
        Hand(context, centre, minutes * 6, radius * 0.75, radius * 0.04, Ink);
        var secondPen = new Pen(Second, radius * 0.015, lineCap: PenLineCap.Round);
        context.DrawLine(secondPen, Polar(centre, -radius * 0.15, seconds * 6), Polar(centre, radius * 0.82, seconds * 6));
        context.DrawEllipse(Ink, null, centre, radius * 0.055, radius * 0.055);
        context.DrawEllipse(Second, null, centre, radius * 0.03, radius * 0.03);
    }

    private static void Hand(DrawingContext context, Point centre, double degrees, double length, double width, IBrush brush) =>
        context.DrawLine(new Pen(brush, width, lineCap: PenLineCap.Round), Polar(centre, -length * 0.12, degrees), Polar(centre, length, degrees));

    private static Point Polar(Point centre, double distance, double degrees)
    {
        double angle = (degrees - 90) * Math.PI / 180;
        return new Point(centre.X + distance * Math.Cos(angle), centre.Y + distance * Math.Sin(angle));
    }
}
