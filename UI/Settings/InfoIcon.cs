using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double InfoIconSize = 15;
        private const int InfoShowDelay = 120;

        private sealed class About(string text) : Control
        {
            public string Text { get; } = text;
        }

        internal sealed class InfoIcon : Border
        {
            protected override Type StyleKeyOverride => typeof(Border);

            public InfoIcon(params string[] texts)
            {
                Background = Brushes.Transparent;
                Padding = new Thickness(7, 2);
                VerticalAlignment = VerticalAlignment.Center;
                Cursor = new Cursor(StandardCursorType.Help);
                Child = new PathIcon { Data = Icons.Info, Width = InfoIconSize, Height = InfoIconSize, Foreground = Palette.TextMuted };
                ToolTip.SetShowDelay(this, InfoShowDelay);
                ToolTip.SetShowOnDisabled(this, true);
                Show(texts);
                PointerPressed += (_, e) => e.Handled = true;
                PointerReleased += (_, e) =>
                {
                    e.Handled = true;
                    ToolTip.SetIsOpen(this, true);
                };
            }

            public void Show(params string[] texts) => ToolTip.SetTip(this, texts.Length == 1 ? texts[0] : string.Join("\n\n", texts.Select(Loc.T)));

            public void Add(string text) => ToolTip.SetTip(this, $"{ToolTip.GetTip(this)}\n\n{Loc.T(text)}");
        }

        private static DockPanel WithInfo(Control label, params string[] texts)
        {
            var icon = new InfoIcon(texts);
            DockPanel.SetDock(icon, Dock.Right);
            var panel = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = label.VerticalAlignment, Margin = label.Margin, Children = { icon, label } };
            label.Margin = default;
            return panel;
        }

        private static T Described<T>(T row, string text) where T : Control
        {
            if (row is not Grid grid) ToolTip.SetTip(row, text);
            else if (grid.Children.OfType<DockPanel>().SelectMany(p => p.Children).OfType<InfoIcon>().FirstOrDefault() is { } icon) icon.Add(text);
            else if (grid.Children.OfType<TextBlock>().FirstOrDefault(t => Grid.GetColumn(t) == 0) is { } label)
            {
                int index = grid.Children.IndexOf(label);
                grid.Children.RemoveAt(index);
                grid.Children.Insert(index, WithInfo(label, text));
            }
            else ToolTip.SetTip(row, text);
            return row;
        }

        private static void DescribeField(Grid row, Control field)
        {
            if (field is ToggleSwitch or ComboBox && ToolTip.GetTip(field) is string { Length: > 0 } tip) Described(row, tip);
        }

        private static InfoIcon? InfoOf(Border card) =>
            ((card.Child as Panel)?.Children.FirstOrDefault() as Panel)?.Children.OfType<InfoIcon>().FirstOrDefault();
    }
}
