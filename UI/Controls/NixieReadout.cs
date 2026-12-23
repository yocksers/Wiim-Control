using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace WiimControl;

sealed class NixieReadout : Control
{
    private const double GlyphWidth = 60;
    private const double GlyphHeight = 100;
    private const double FadeMs = 160;
    private static readonly Color Ember = Color.FromRgb(255, 106, 16);
    private static readonly Color Core = Color.FromRgb(255, 154, 72);
    private static readonly Color Hot = Color.FromRgb(255, 226, 184);
    private static readonly StreamGeometry[] Glyphs =
    [
        StreamGeometry.Parse("M30,2 C47,2 56,22 56,50 C56,78 47,98 30,98 C13,98 4,78 4,50 C4,22 13,2 30,2 Z"),
        StreamGeometry.Parse("M20,18 L34,2 L34,98"),
        StreamGeometry.Parse("M6,24 C6,10 17,2 30,2 C44,2 54,11 54,25 C54,42 40,54 6,98 L56,98"),
        StreamGeometry.Parse("M8,2 L52,2 L28,40 C44,40 56,52 56,68 C56,86 44,98 30,98 C18,98 8,92 4,82"),
        StreamGeometry.Parse("M42,98 L42,2 L4,70 L58,70"),
        StreamGeometry.Parse("M52,2 L12,2 L8,44 C14,38 22,36 30,36 C46,36 56,50 56,66 C56,84 44,98 30,98 C18,98 8,92 4,82"),
        StreamGeometry.Parse("M48,6 C42,3 36,2 30,2 C14,2 4,24 4,56 C4,84 14,98 30,98 C46,98 56,86 56,68 C56,50 46,40 30,40 C18,40 8,48 4,58"),
        StreamGeometry.Parse("M4,2 L56,2 L20,98"),
        StreamGeometry.Parse("M30,46 C16,46 8,38 8,24 C8,10 18,2 30,2 C42,2 52,10 52,24 C52,38 44,46 30,46 C14,46 4,56 4,72 C4,88 16,98 30,98 C44,98 56,88 56,72 C56,56 46,46 30,46 Z"),
        StreamGeometry.Parse("M12,94 C18,97 24,98 30,98 C46,98 56,76 56,44 C56,16 46,2 30,2 C14,2 4,14 4,32 C4,50 14,60 30,60 C42,60 52,52 56,42")
    ];
    private static readonly (double Width, byte Alpha, Color Color)[] GlowLayers =
    [
        (26, 16, Ember), (15, 38, Ember), (8, 105, Ember), (4, 255, Core), (1.6, 190, Hot)
    ];
    private static readonly IBrush GlassBrush = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.FromRgb(34, 20, 12), 0), new GradientStop(Color.FromRgb(58, 32, 16), 0.5), new GradientStop(Color.FromRgb(30, 18, 10), 1) }
    };
    private static readonly IPen GlassPen = new Pen(new SolidColorBrush(Color.FromArgb(60, 255, 230, 200)), 1.5);
    private static readonly IBrush ShineBrush = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.FromArgb(0, 255, 255, 255), 0), new GradientStop(Color.FromArgb(34, 255, 255, 255), 0.5), new GradientStop(Color.FromArgb(0, 255, 255, 255), 1) }
    };
    private static readonly IBrush SocketBrush = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.FromRgb(58, 58, 58), 0), new GradientStop(Color.FromRgb(21, 21, 21), 1) }
    };
    private static readonly IPen MeshPen = new Pen(new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)), 0.6);
    private static readonly IPen SlashPen = new Pen(new SolidColorBrush(Color.FromArgb(110, 255, 170, 100)), 3, lineCap: PenLineCap.Round);

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private string _text = string.Empty;
    private char[] _previous = [];
    private double[] _changedAt = [];
    private Geometry? _mesh;
    private Size _meshSize;

    public double TubeWidth { get; init; } = 120;
    public double TubeHeight { get; init; } = 210;
    public double TubeGap { get; init; } = 7;

    private double SocketHeight => TubeHeight * 0.11;
    private double ColonWidth => TubeWidth * 0.22;
    private double SlashWidth => TubeWidth * 0.75;

    public string Text
    {
        get => _text;
        set
        {
            value ??= string.Empty;
            if (value == _text) return;
            bool sameShape = value.Length == _text.Length;
            double now = _clock.Elapsed.TotalMilliseconds;
            var previous = new char[value.Length];
            var changed = new double[value.Length];
            for (int i = 0; i < value.Length; i++)
            {
                bool fade = sameShape && _text[i] != value[i] && IsTube(value[i]);
                previous[i] = fade ? _text[i] : value[i];
                changed[i] = fade ? now : double.NegativeInfinity;
            }
            _previous = previous;
            _changedAt = changed;
            _text = value;
            if (!sameShape) InvalidateMeasure();
            InvalidateVisual();
        }
    }

    private static bool IsTube(char c) => c is ' ' || char.IsAsciiDigit(c);

    private double WidthOf(char c) => c switch
    {
        ':' => ColonWidth,
        '/' => SlashWidth,
        '-' => SlashWidth,
        _ => TubeWidth + TubeGap * 2
    };

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = 0;
        foreach (char c in _text) width += WidthOf(c);
        return new Size(width, TubeHeight + SocketHeight);
    }

    public override void Render(DrawingContext context)
    {
        double now = _clock.Elapsed.TotalMilliseconds;
        bool fading = false;
        double x = 0;
        for (int i = 0; i < _text.Length; i++)
        {
            char c = _text[i];
            switch (c)
            {
                case ':':
                    DrawColon(context, x);
                    break;
                case '/':
                    context.DrawLine(SlashPen, new Point(x + SlashWidth * 0.62, TubeHeight * 0.3), new Point(x + SlashWidth * 0.38, TubeHeight * 0.75));
                    break;
                case '-':
                    context.DrawLine(SlashPen, new Point(x + SlashWidth * 0.25, TubeHeight * 0.52), new Point(x + SlashWidth * 0.75, TubeHeight * 0.52));
                    break;
                default:
                    double t = Math.Clamp((now - _changedAt[i]) / FadeMs, 0, 1);
                    if (t < 1) fading = true;
                    DrawTube(context, x + TubeGap, c, _previous[i], t);
                    break;
            }
            x += WidthOf(c);
        }
        if (fading) TopLevel.GetTopLevel(this)?.RequestAnimationFrame(_ => InvalidateVisual());
    }

    private void DrawTube(DrawingContext context, double left, char digit, char previous, double t)
    {
        var glass = new Rect(left, 0, TubeWidth, TubeHeight);
        var shape = new RoundedRect(glass, new CornerRadius(TubeWidth / 2, TubeWidth / 2, 10, 10));
        context.DrawRectangle(GlassBrush, null, shape);
        using (context.PushClip(shape))
        {
            using (context.PushTransform(Matrix.CreateTranslation(left, 0))) context.DrawGeometry(null, MeshPen, MeshFor(TubeWidth, TubeHeight));
            double glyphHeight = TubeHeight * 0.62;
            double scale = glyphHeight / GlyphHeight;
            double glyphLeft = left + (TubeWidth - GlyphWidth * scale) / 2;
            double glyphTop = TubeHeight * 0.2;
            using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(glyphLeft, glyphTop)))
            {
                var ghost = new Pen(new SolidColorBrush(Color.FromArgb(26, 190, 140, 110)), 1.4 / scale);
                foreach (var glyph in Glyphs) context.DrawGeometry(null, ghost, glyph);
            }
            double level = (char.IsAsciiDigit(digit) ? t : 0) + (t < 1 && char.IsAsciiDigit(previous) ? 1 - t : 0);
            if (level > 0.01)
            {
                var halo = new RadialGradientBrush
                {
                    GradientStops =
                    {
                        new GradientStop(Color.FromArgb((byte)(140 * level), 255, 110, 20), 0), new GradientStop(Color.FromArgb((byte)(55 * level), 255, 90, 10), 0.45),
                        new GradientStop(Color.FromArgb(0, 255, 80, 0), 1)
                    }
                };
                double haloHeight = TubeHeight * 0.85, haloWidth = TubeWidth * 1.1;
                context.DrawEllipse(halo, null, new Rect(left + (TubeWidth - haloWidth) / 2, (TubeHeight - haloHeight) / 2, haloWidth, haloHeight));
            }
            using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(glyphLeft, glyphTop)))
            {
                double size = TubeHeight / 210;
                if (t < 1 && char.IsAsciiDigit(previous)) DrawGlow(context, Glyphs[previous - '0'], scale, size, 1 - t);
                if (char.IsAsciiDigit(digit)) DrawGlow(context, Glyphs[digit - '0'], scale, size, t);
            }
            context.DrawRectangle(ShineBrush, null, new RoundedRect(new Rect(left + TubeWidth * 0.12, TubeHeight * 0.09, TubeWidth * 0.18, TubeHeight * 0.75), 8));
        }
        context.DrawRectangle(null, GlassPen, shape);
        context.DrawRectangle(SocketBrush, null, new RoundedRect(new Rect(left - TubeGap, TubeHeight, TubeWidth + TubeGap * 2, SocketHeight), 4));
    }

    private static void DrawGlow(DrawingContext context, Geometry glyph, double scale, double size, double level)
    {
        if (level <= 0.01) return;
        foreach (var (width, alpha, color) in GlowLayers)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(alpha * level), color.R, color.G, color.B)), width * size / scale,
                lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            context.DrawGeometry(null, pen, glyph);
        }
    }

    private void DrawColon(DrawingContext context, double left)
    {
        double dot = TubeWidth * 0.13, centre = left + ColonWidth / 2;
        foreach (double y in new[] { TubeHeight * 0.38, TubeHeight * 0.62 })
        {
            var halo = new RadialGradientBrush
            {
                GradientStops = { new GradientStop(Color.FromArgb(130, 255, 106, 16), 0), new GradientStop(Color.FromArgb(0, 255, 90, 0), 1) }
            };
            context.DrawEllipse(halo, null, new Point(centre, y), dot * 2.2, dot * 2.2);
            context.DrawEllipse(new SolidColorBrush(Core), null, new Point(centre, y), dot / 2, dot / 2);
        }
    }

    private Geometry MeshFor(double width, double height)
    {
        var size = new Size(width, height);
        if (_mesh != null && _meshSize == size) return _mesh;
        var mesh = new StreamGeometry();
        using (var draw = mesh.Open())
        {
            double step = Math.Max(5, width / 17), slant = height * 0.25;
            for (double x = -slant; x < width + slant; x += step)
            {
                draw.BeginFigure(new Point(x, 0), false);
                draw.LineTo(new Point(x - slant, height));
                draw.EndFigure(false);
                draw.BeginFigure(new Point(x, 0), false);
                draw.LineTo(new Point(x + slant, height));
                draw.EndFigure(false);
            }
        }
        _mesh = mesh;
        _meshSize = size;
        return mesh;
    }
}
