using Avalonia;
using Avalonia.Controls;

namespace WiimControl;

class ContentText : TextBlock
{
    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty && change.NewValue is string text) Loc.NoteContent(text);
    }
}
