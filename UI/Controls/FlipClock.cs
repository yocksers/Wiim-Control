using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace WiimControl;

sealed class FlipDigit : Control
{
    private const double FlipSeconds = 0.6;
    private static readonly IBrush CardTop = new SolidColorBrush(Color.Parse("#2A2A2A"));
    private static readonly IBrush CardBottom = new SolidColorBrush(Color.Parse("#222222"));
    private static readonly IBrush FlapShade = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0));
    private static readonly IPen Seam = new Pen(new SolidColorBrush(Color.Parse("#0A0A0A")), 3);
    private static readonly Typeface Face = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);

    private readonly FrameTimer _timer = new() { Capped = true };
    private string _shown = string.Empty;
    private string _previous = string.Empty;
    private DateTime _flipStart = DateTime.MinValue;

    public FlipDigit(double width, double height)
    {
        Width = width;
        Height = height;
        _timer.Host = this;
        _timer.Tick += (_, _) =>
        {
            InvalidateVisual();
            if (Progress >= 1) _timer.Stop();
        };
    }

    private double Progress => Math.Clamp((DateTime.UtcNow - _flipStart).TotalSeconds / FlipSeconds, 0, 1);

    public void Show(string text, bool animate)
    {
        if (text == _shown) return;
        _previous = _shown;
        _shown = text;
        _flipStart = animate && _previous.Length > 0 ? DateTime.UtcNow : DateTime.MinValue;
        if (_flipStart != DateTime.MinValue) _timer.Start();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        double width = Bounds.Width, height = Bounds.Height, middle = height / 2, radius = width * 0.09;
        if (width <= 0 || height <= 0) return;
        var top = new Rect(0, 0, width, middle);
        var bottom = new Rect(0, middle, width, middle);
        double progress = Progress;
        string old = progress < 1 ? _previous : _shown;

        DrawHalf(context, top, CardTop, _shown, radius, topHalf: true);
        DrawHalf(context, bottom, CardBottom, progress < 1 ? old : _shown, radius, topHalf: false);
        if (progress < 0.5)
        {
            double scale = 1 - progress * 2;
            using (context.PushTransform(Matrix.CreateTranslation(0, -middle) * Matrix.CreateScale(1, scale) * Matrix.CreateTranslation(0, middle)))
            {
                DrawHalf(context, top, CardTop, old, radius, topHalf: true);
                context.FillRectangle(FlapShade, top);
            }
        }
        else if (progress < 1)
        {
            double scale = (progress - 0.5) * 2;
            using (context.PushTransform(Matrix.CreateTranslation(0, -middle) * Matrix.CreateScale(1, scale) * Matrix.CreateTranslation(0, middle)))
                DrawHalf(context, bottom, CardBottom, _shown, radius, topHalf: false);
        }
        context.DrawLine(Seam, new Point(0, middle), new Point(width, middle));
    }

    private void DrawHalf(DrawingContext context, Rect half, IBrush card, string text, double radius, bool topHalf)
    {
        var shape = new RoundedRect(half, topHalf ? radius : 0, topHalf ? radius : 0, topHalf ? 0 : radius, topHalf ? 0 : radius);
        context.DrawRectangle(card, null, shape);
        if (text.Length == 0 || Bounds.Height <= 0) return;
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, Bounds.Height * 0.78, Brushes.White);
        var origin = new Point((Bounds.Width - formatted.WidthIncludingTrailingWhitespace) / 2, (Bounds.Height - formatted.Height) / 2);
        using (context.PushClip(half)) context.DrawText(formatted, origin);
    }
}

sealed class FlipClock : StackPanel
{
    private readonly FlipDigit[] _digits;
    private readonly TextBlock _suffix = new()
    {
        FontSize = 28, FontWeight = FontWeight.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 0, 6)
    };
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };

    public FlipClock(double digitWidth = 104, double digitHeight = 150)
    {
        Orientation = Orientation.Horizontal;
        Spacing = 8;
        _digits = Enumerable.Range(0, 4).Select(_ => new FlipDigit(digitWidth, digitHeight)).ToArray();
        var colon = new TextBlock
        {
            Text = ":", FontSize = digitHeight * 0.55, FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, digitHeight * 0.08)
        };
        Children.AddRange([_digits[0], _digits[1], colon, _digits[2], _digits[3], _suffix]);
        _tick.Tick += (_, _) => ShowTime(animate: true);
        DetachedFromVisualTree += (_, _) => Running = false;
    }

    public bool Running
    {
        get => _tick.IsEnabled;
        set
        {
            if (value == _tick.IsEnabled) return;
            if (!value)
            {
                _tick.Stop();
                return;
            }
            ShowTime(animate: false);
            _tick.Start();
        }
    }

    private int _hourMode;

    public int HourMode
    {
        get => _hourMode;
        set
        {
            if (_hourMode == value) return;
            _hourMode = value;
            if (_tick.IsEnabled) ShowTime(animate: false);
        }
    }

    public static bool SystemTwentyFourHour => CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H');

    private bool TwentyFourHour => _hourMode switch
    {
        24 => true,
        12 => false,
        _ => SystemTwentyFourHour
    };

    private void ShowTime(bool animate)
    {
        var now = DateTime.Now;
        bool full = TwentyFourHour;
        int hour = full ? now.Hour : (now.Hour % 12 == 0 ? 12 : now.Hour % 12);
        string text = hour.ToString("00", CultureInfo.InvariantCulture) + now.Minute.ToString("00", CultureInfo.InvariantCulture);
        bool visible = IsEffectivelyVisible;
        for (int i = 0; i < 4; i++) _digits[i].Show(text[i].ToString(), animate && visible);
        _suffix.Text = full ? string.Empty : now.Hour < 12 ? "AM" : "PM";
        _suffix.IsVisible = !full;
    }
}
