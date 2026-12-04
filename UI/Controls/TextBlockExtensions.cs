using Avalonia.Controls;

namespace WiimControl;

static class TextBlockExtensions
{
    public static T HideWhenEmpty<T>(this T text) where T : TextBlock
    {
        text.IsVisible = !string.IsNullOrEmpty(text.Text);
        text.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty) text.IsVisible = !string.IsNullOrEmpty(text.Text);
        };
        return text;
    }
}
