using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace WiimControl;

sealed class ArtworkView : Border
{
    private readonly Image _image = new() { Stretch = Stretch.UniformToFill, IsVisible = false };
    private readonly PathIcon _placeholder = new()
    {
        Data = Icons.Music, Width = 26, Height = 26, Foreground = Palette.TextMuted,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };

    private const double FlipSeconds = 0.8;
    private const double FlipDepthPerPixel = 4.2;
    private static readonly TimeSpan EmptyHold = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(3);

    private readonly Rotate3DTransform _flip = new();
    private readonly FrameTimer _flipTimer = new();
    private readonly DispatcherTimer _emptyTimer = new() { Interval = EmptyHold };
    private Bitmap? _bitmap;
    private DateTime _flipStart;
    private DateTime _attachedAt;
    private StreamGeometry? _pendingIcon;

    public ArtworkView()
    {
        Width = 58;
        Height = 58;
        CornerRadius = new CornerRadius(8);
        ClipToBounds = true;
        Background = Palette.Input;
        Margin = new Thickness(0, 0, 14, 0);
        Child = new Panel { Children = { _placeholder, _image } };
        _flipTimer.Host = this;
        _flipTimer.Tick += (_, _) => StepFlip();
        _emptyTimer.Tick += (_, _) =>
        {
            _emptyTimer.Stop();
            if (_bitmap != null) return;
            if (CanFlip) StartFlip();
            else
            {
                EndFlip();
                Show(null);
            }
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attachedAt = DateTime.UtcNow;
    }

    private bool CanFlip => FlipOnChange && IsEffectivelyVisible && TopLevel.GetTopLevel(this) != null;

    private bool Settled => DateTime.UtcNow - _attachedAt > SettleTime;

    public bool FlipOnChange { get; set; }

    public bool Shows(Bitmap bitmap) => ReferenceEquals(_bitmap, bitmap) || ReferenceEquals(_image.Source, bitmap);

    public string ImageUrl { get; set; } = string.Empty;

    public StreamGeometry PlaceholderIcon
    {
        get => _pendingIcon ?? _placeholder.Data as StreamGeometry ?? Icons.Music;
        set
        {
            if (_pendingIcon != null)
            {
                _pendingIcon = value;
                return;
            }
            if (ReferenceEquals(_placeholder.Data, value)) return;
            if (_image.Source == null && _bitmap == null && CanFlip && Settled)
            {
                _pendingIcon = value;
                StartFlip();
            }
            else _placeholder.Data = value;
        }
    }

    public double PlaceholderSize
    {
        set => _placeholder.Width = _placeholder.Height = value;
    }

    public event Action? BitmapChanged;

    public Bitmap? Bitmap
    {
        get => _bitmap;
        set
        {
            _bitmap = value;
            var shown = _image.Source as Bitmap;
            if (!CanFlip)
            {
                _emptyTimer.Stop();
                EndFlip();
                Show(value);
            }
            else if (shown == null)
            {
                _emptyTimer.Stop();
                if (value != null && Settled) StartFlip();
                else if (!_flipTimer.IsEnabled) Show(value);
            }
            else if (value == null) _emptyTimer.Start();
            else
            {
                _emptyTimer.Stop();
                if (!ReferenceEquals(value, shown) || _flipTimer.IsEnabled) StartFlip();
            }
            BitmapChanged?.Invoke();
        }
    }

    private void Show(Bitmap? bitmap)
    {
        _image.Source = bitmap;
        _image.IsVisible = bitmap != null;
        _placeholder.IsVisible = bitmap == null;
    }

    private void StartFlip()
    {
        if (_flipTimer.IsEnabled) return;
        _flip.Depth = Math.Max(Bounds.Width, 1) * FlipDepthPerPixel;
        RenderTransform = _flip;
        _flipStart = DateTime.UtcNow;
        _flipTimer.Start();
    }

    private void StepFlip()
    {
        double progress = (DateTime.UtcNow - _flipStart).TotalSeconds / FlipSeconds;
        if (progress >= 1)
        {
            EndFlip();
            return;
        }
        double angle = progress * progress * (3 - 2 * progress) * 180;
        bool front = angle < 90;
        if (!front) ShowTarget();
        _flip.AngleY = front ? angle : angle - 180;
    }

    private void ShowTarget()
    {
        if (!ReferenceEquals(_image.Source, _bitmap)) Show(_bitmap);
        if (_pendingIcon == null) return;
        _placeholder.Data = _pendingIcon;
        _pendingIcon = null;
    }

    private void EndFlip()
    {
        _flipTimer.Stop();
        _flip.AngleY = 0;
        ShowTarget();
    }
}
