using System.Collections.Specialized;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace WiimControl;

sealed class FitComboBox : ComboBox
{
    private const double Chrome = 60;
    private const double Smallest = 96;

    public FitComboBox()
    {
        MinWidth = Smallest;
        ((INotifyCollectionChanged)Items).CollectionChanged += (_, _) => InvalidateMeasure();
    }

    protected override Type StyleKeyOverride => typeof(ComboBox);

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = base.MeasureOverride(availableSize);
        double widest = 0;
        var typeface = new Typeface(FontFamily, FontStyle, FontWeight);
        foreach (var item in Items)
        {
            string? text = item switch
            {
                ContentControl { Content: string content } => content,
                ContentControl { Content: TextBlock block } => block.Text,
                string plain => plain,
                _ => null
            };
            if (string.IsNullOrEmpty(text)) continue;
            var formatted = new FormattedText(Loc.T(text), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, FontSize, null);
            widest = Math.Max(widest, formatted.WidthIncludingTrailingWhitespace);
        }
        if (!string.IsNullOrEmpty(PlaceholderText))
            widest = Math.Max(widest, new FormattedText(Loc.T(PlaceholderText), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, FontSize, null)
                .WidthIncludingTrailingWhitespace);
        double width = Math.Min(Math.Max(size.Width, Math.Ceiling(widest + Chrome)), availableSize.Width);
        return new Size(width, size.Height);
    }
}
