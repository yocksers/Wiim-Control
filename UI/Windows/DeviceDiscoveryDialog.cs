using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace WiimControl;

static class DeviceDiscoveryDialog
{
    private const double ListWidth = 440;
    private const double ListMaxHeight = 440;

    public static async Task<DiscoveryResult?> ChooseAsync(Window? owner, DiscoveryResult found, double scale)
    {
        var rows = new StackPanel();
        var wiims = new List<(KnownDevice Device, CheckBox Box)>();
        var others = new List<(UpnpRenderer Device, CheckBox Box)>();
        if (found.Wiims.Count > 0)
        {
            rows.Children.Add(Heading("WiiM devices", null));
            foreach (var device in found.Wiims)
                wiims.Add((device, AddRow(rows, Icons.Speaker, device.Name, device.Ip, isChecked: true)));
        }
        if (found.Others.Count > 0)
        {
            if (found.Wiims.Count > 0)
                rows.Children.Add(new Border { Height = 1, Background = Palette.InputHover, Margin = new Thickness(0, 14, 0, 4) });
            rows.Children.Add(Heading("Other devices", "Controlled with UPnP: volume, playback and what's playing."));
            foreach (var device in found.Others)
            {
                string detail = device.Description.Length > 0 ? $"{device.Description}  ·  {device.Ip}" : device.Ip;
                others.Add((device, AddRow(rows, Icons.Speaker, device.Name, detail, isChecked: false)));
            }
        }
        var content = new StackPanel
        {
            Width = ListWidth,
            Children =
            {
                new TextBlock { Text = "Choose the devices to add:", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) },
                new ScrollViewer { MaxHeight = ListMaxHeight, Content = rows }
            }
        };
        if (!await Dialogs.ChooseAsync(owner, content, "Add", scale)) return null;
        return new DiscoveryResult(
            wiims.Where(w => w.Box.IsChecked == true).Select(w => w.Device).ToList(),
            others.Where(o => o.Box.IsChecked == true).Select(o => o.Device).ToList());
    }

    private static StackPanel Heading(string text, string? note)
    {
        var heading = new StackPanel { Margin = new Thickness(4, 6, 4, 6) };
        heading.Children.Add(new TextBlock { Text = text, FontWeight = FontWeight.SemiBold });
        if (note != null) heading.Children.Add(new TextBlock { Text = note, Classes = { "muted", "small" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        return heading;
    }

    private static CheckBox AddRow(StackPanel rows, StreamGeometry icon, string name, string detail, bool isChecked)
    {
        var box = new CheckBox { IsChecked = isChecked, VerticalAlignment = VerticalAlignment.Center };
        var text = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0),
            Children =
            {
                new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = detail, Classes = { "muted", "small" }, TextTrimming = TextTrimming.CharacterEllipsis }
            }
        };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), MinHeight = 52, Background = Brushes.Transparent };
        row.Children.Add(new PathIcon { Data = icon, Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        Grid.SetColumn(box, 2);
        row.Children.Add(box);
        row.Cursor = new Cursor(StandardCursorType.Hand);
        row.Tapped += (_, e) =>
        {
            if (e.Source is Visual source && (source == box || box.IsVisualAncestorOf(source))) return;
            box.IsChecked = box.IsChecked != true;
        };
        rows.Children.Add(new Border
        {
            Child = row, BorderBrush = Palette.Input, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(4, 0)
        });
        return box;
    }
}
