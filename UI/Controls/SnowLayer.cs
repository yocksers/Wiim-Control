using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace WiimControl;

sealed class SnowLayer : Control
{
    private sealed class Flake
    {
        public required double Size;
        public required double Speed;
        public required double Phase;
        public required double Sway;
        public required IBrush Brush;
        public double X = double.NaN;
        public double Y = double.NaN;
    }

    private readonly Flake[] _flakes;
    private int _active;
    private double _scale = 1;

    public SnowLayer(int most)
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        _flakes = new Flake[most];
        for (int i = 0; i < most; i++)
            _flakes[i] = new Flake
            {
                Size = 3 + Random.Shared.NextDouble() * 5,
                Speed = 28 + Random.Shared.NextDouble() * 40,
                Phase = Random.Shared.NextDouble() * Math.PI * 2,
                Sway = 10 + Random.Shared.NextDouble() * 18,
                Brush = new ImmutableSolidColorBrush(Color.FromArgb((byte)(120 + Random.Shared.Next(110)), 255, 255, 255))
            };
    }

    public void Step(double dt, double t, double scale, int active)
    {
        double width = Bounds.Width, height = Bounds.Height;
        if (width <= 0 || height <= 0) return;
        _scale = scale;
        _active = Math.Clamp(active, 0, _flakes.Length);
        for (int i = 0; i < _active; i++)
        {
            var flake = _flakes[i];
            if (double.IsNaN(flake.Y)) flake.Y = Random.Shared.NextDouble() * height;
            if (double.IsNaN(flake.X) || flake.X < -40 || flake.X > width + 40) flake.X = Random.Shared.NextDouble() * width;
            flake.Y += flake.Speed * scale * dt;
            flake.X += Math.Sin(t * 0.9 + flake.Phase) * flake.Sway * scale * dt;
            if (flake.Y > height)
            {
                flake.Y = -flake.Size * scale;
                flake.X = Random.Shared.NextDouble() * width;
            }
        }
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        for (int i = 0; i < _active; i++)
        {
            var flake = _flakes[i];
            if (double.IsNaN(flake.X) || double.IsNaN(flake.Y)) continue;
            double radius = flake.Size * _scale / 2;
            context.DrawEllipse(flake.Brush, null, new Point(flake.X + radius, flake.Y + radius), radius, radius);
        }
    }
}
