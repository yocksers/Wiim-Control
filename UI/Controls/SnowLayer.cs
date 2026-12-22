using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Rendering.Composition;

namespace WiimControl;

sealed class SnowLayer : Control
{
    private sealed record Settings(double Scale, int Active, bool Running);

    private readonly int _most;
    private CompositionCustomVisual? _visual;
    private Settings _settings = new(1, 0, false);

    public SnowLayer(int most)
    {
        _most = most;
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public void Step(double dt, double t, double scale, int active) => Configure(scale, Math.Clamp(active, 0, _most), true);

    public void Stop() => Configure(_settings.Scale, _settings.Active, false);

    private void Configure(double scale, int active, bool running)
    {
        var settings = new Settings(scale, active, running && IsVisible);
        if (settings == _settings) return;
        _settings = settings;
        _visual?.SendHandlerMessage(settings);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (ElementComposition.GetElementVisual(this)?.Compositor is not { } compositor) return;
        _visual = compositor.CreateCustomVisual(new Handler(_most));
        _visual.Size = new Vector(Bounds.Width, Bounds.Height);
        ElementComposition.SetElementChildVisual(this, _visual);
        _visual.SendHandlerMessage(_settings);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _visual?.SendHandlerMessage(_settings with { Running = false });
        ElementComposition.SetElementChildVisual(this, null);
        _visual = null;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty && _visual != null) _visual.Size = new Vector(Bounds.Width, Bounds.Height);
        if (change.Property == IsVisibleProperty) Configure(_settings.Scale, _settings.Active, IsVisible && _settings.Running);
    }

    private sealed class Handler : CompositionCustomVisualHandler
    {
        private sealed class Flake
        {
            public required double Size;
            public required double Speed;
            public required double Phase;
            public required double Sway;
            public required IImmutableBrush Brush;
            public double X = double.NaN;
            public double Y = double.NaN;
        }

        private readonly Flake[] _flakes;
        private Settings _settings = new(1, 0, false);
        private TimeSpan? _last;

        public Handler(int most)
        {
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

        public override void OnMessage(object message)
        {
            if (message is not Settings settings) return;
            bool start = settings.Running && !_settings.Running;
            _settings = settings;
            if (start)
            {
                _last = null;
                RegisterForNextAnimationFrameUpdate();
            }
            Invalidate();
        }

        public override void OnAnimationFrameUpdate()
        {
            if (!_settings.Running) return;
            var now = CompositionNow;
            double dt = _last is { } last ? Math.Min(0.1, (now - last).TotalSeconds) : 0;
            _last = now;
            Move(dt, now.TotalSeconds);
            Invalidate();
            RegisterForNextAnimationFrameUpdate();
        }

        private void Move(double dt, double t)
        {
            double width = EffectiveSize.X, height = EffectiveSize.Y, scale = _settings.Scale;
            if (width <= 0 || height <= 0) return;
            for (int i = 0; i < _settings.Active; i++)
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
        }

        public override void OnRender(ImmediateDrawingContext context)
        {
            if (!_settings.Running) return;
            double scale = _settings.Scale;
            for (int i = 0; i < _settings.Active; i++)
            {
                var flake = _flakes[i];
                if (double.IsNaN(flake.X) || double.IsNaN(flake.Y)) continue;
                double radius = flake.Size * scale / 2;
                context.DrawEllipse(flake.Brush, null, new Point(flake.X + radius, flake.Y + radius), radius, radius);
            }
        }
    }
}
