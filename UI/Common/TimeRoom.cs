using System.Globalization;
using Avalonia.Controls;
using Avalonia.Media;

namespace WiimControl;

internal static class TimeRoom
{
    internal static void Reserve(TextBlock label, Func<int> maximum)
    {
        double least = label.MinWidth;
        (string Pattern, double Size, FontFamily Family, FontWeight Weight) last = default;
        void Fit()
        {
            string pattern = Pattern(label.Text, maximum());
            var now = (pattern, label.FontSize, label.FontFamily, label.FontWeight);
            if (now == last) return;
            last = now;
            label.MinWidth = Math.Max(least, Widest(pattern, label));
        }
        label.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty || e.Property == TextBlock.FontSizeProperty || e.Property == TextBlock.FontFamilyProperty ||
                e.Property == TextBlock.FontWeightProperty) Fit();
        };
        Fit();
    }

    internal static string Pattern(string? text, int maximum) =>
        string.IsNullOrEmpty(text) ? string.Empty : (text[0] == '-' ? "-" : string.Empty) + WiimController.FormatTime(Math.Max(0, maximum));

    internal static double Widest(string pattern, TextBlock label)
    {
        if (pattern.Length == 0) return 0;
        var face = new Typeface(label.FontFamily, label.FontStyle, label.FontWeight);
        double widest = 0;
        for (char digit = '0'; digit <= '9'; digit++)
        {
            string text = string.Concat(pattern.Select(c => char.IsAsciiDigit(c) ? digit : c));
            widest = Math.Max(widest, new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, label.FontSize, null).WidthIncludingTrailingWhitespace);
        }
        return Math.Ceiling(widest);
    }
}
