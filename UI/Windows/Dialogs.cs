using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

static class Dialogs
{
    private static Window NewDialog(double scale, Control content)
    {
        var window = new Window
        {
            Title = "Wiim Control",
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new ScaledContent
            {
                Scale = scale,
                Child = new Border { Padding = new Thickness(20, 18), Child = content }
            }
        };
        WindowChrome.Apply(window);
        return window;
    }

    private static async Task<T> ShowAsync<T>(Window dialog, Window? owner, Func<T> result)
    {
        if (owner != null && owner.IsVisible)
        {
            await dialog.ShowDialog(owner);
            return result();
        }
        var closed = new TaskCompletionSource();
        dialog.Closed += (_, _) => closed.TrySetResult();
        dialog.Show();
        dialog.Activate();
        await closed.Task;
        return result();
    }

    private static StackPanel ButtonRow(params Button[] buttons)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8, Margin = new Thickness(0, 16, 0, 0)
        };
        foreach (var b in buttons) row.Children.Add(b);
        return row;
    }

    private static Button DialogButton(string text, bool accent = false)
    {
        var button = new Button { Content = text, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        button.Classes.Add("pill");
        if (accent) button.Classes.Add("accent");
        return button;
    }

    private static TextBlock Message(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 440
    };

    public static Task MessageAsync(Window? owner, string message, double scale = 1)
    {
        var ok = DialogButton("OK", accent: true);
        ok.IsDefault = true;
        ok.IsCancel = true;
        var window = NewDialog(scale, new StackPanel { Children = { Message(message), ButtonRow(ok) } });
        ok.Click += (_, _) => window.Close();
        return ShowAsync(window, owner, () => true);
    }

    public static Task GuideAsync(Window? owner, string title, IReadOnlyList<string> steps, double scale = 1)
    {
        var ok = DialogButton("OK", accent: true);
        ok.IsDefault = true;
        ok.IsCancel = true;
        var list = new StackPanel { Spacing = 10, MaxWidth = 460 };
        list.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 16, TextWrapping = TextWrapping.Wrap, MaxWidth = 460, Margin = new Thickness(0, 0, 0, 4) });
        for (int i = 0; i < steps.Count; i++)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            row.Children.Add(new TextBlock { Text = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + ".", FontWeight = FontWeight.SemiBold, Width = 22 });
            var text = new TextBlock { Text = steps[i], TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            list.Children.Add(row);
        }
        var window = NewDialog(scale, new StackPanel { Children = { list, ButtonRow(ok) } });
        ok.Click += (_, _) => window.Close();
        return ShowAsync(window, owner, () => true);
    }

    public static Task<int> ButtonsAsync(Window? owner, string message, double scale, params string[] buttons)
    {
        int answer = -1;
        var controls = buttons.Select((text, i) => DialogButton(text, accent: i == 0)).ToArray();
        controls[0].IsDefault = true;
        controls[^1].IsCancel = true;
        var window = NewDialog(scale, new StackPanel { Children = { Message(message), ButtonRow(controls) } });
        for (int i = 0; i < controls.Length; i++)
        {
            int index = i;
            controls[i].Click += (_, _) => { answer = index; window.Close(); };
        }
        return ShowAsync(window, owner, () => answer);
    }

    public static Task<bool> ChooseAsync(Window? owner, Control content, string okText, double scale = 1, Action<Button>? prepare = null)
    {
        bool answer = false;
        var ok = DialogButton(okText, accent: true);
        prepare?.Invoke(ok);
        var cancel = DialogButton("Cancel");
        ok.IsDefault = true;
        cancel.IsCancel = true;
        var window = NewDialog(scale, new StackPanel { Children = { content, ButtonRow(ok, cancel) } });
        ok.Click += (_, _) => { answer = true; window.Close(); };
        cancel.Click += (_, _) => window.Close();
        return ShowAsync(window, owner, () => answer);
    }

    public static Task<bool> ConfirmAsync(Window? owner, string message, double scale = 1)
    {
        bool answer = false;
        var yes = DialogButton("Yes", accent: true);
        var no = DialogButton("No");
        yes.IsDefault = true;
        no.IsCancel = true;
        var window = NewDialog(scale, new StackPanel { Children = { Message(message), ButtonRow(yes, no) } });
        yes.Click += (_, _) => { answer = true; window.Close(); };
        no.Click += (_, _) => window.Close();
        return ShowAsync(window, owner, () => answer);
    }

    public static Task<bool> LinuxSetupAsync(Window? owner, IReadOnlyList<LinuxProblem> problems, double scale = 1)
    {
        bool dismiss = false;
        var ok = DialogButton("OK", accent: true);
        var never = DialogButton("Don't show again");
        ok.IsDefault = true;
        ok.IsCancel = true;
        var list = new StackPanel { Spacing = 16, MaxWidth = 520 };
        list.Children.Add(new TextBlock { Text = "Some parts of Wiim Control need a little setup on this computer.", TextWrapping = TextWrapping.Wrap, MaxWidth = 520 });
        Window? window = null;
        foreach (var problem in problems)
        {
            var part = new StackPanel { Spacing = 6 };
            part.Children.Add(new TextBlock { Text = problem.Title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, MaxWidth = 520 });
            part.Children.Add(new TextBlock { Text = problem.Detail, TextWrapping = TextWrapping.Wrap, MaxWidth = 520, Classes = { "muted" } });
            if (problem.Command.Length > 0)
            {
                var command = new TextBox
                {
                    Text = problem.Command, IsReadOnly = true, FontFamily = new FontFamily("DejaVu Sans Mono, Liberation Mono, Cascadia Mono, Consolas, monospace"),
                    TextWrapping = TextWrapping.Wrap, VerticalContentAlignment = VerticalAlignment.Center
                };
                var copy = DialogButton("Copy command");
                copy.Margin = new Thickness(8, 0, 0, 0);
                copy.Click += async (_, _) =>
                {
                    if (window == null || TopLevel.GetTopLevel(window)?.Clipboard is not { } clipboard) return;
                    await clipboard.SetTextAsync(problem.Command);
                    copy.Content = "Copied";
                };
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                Grid.SetColumn(copy, 1);
                row.Children.Add(command);
                row.Children.Add(copy);
                part.Children.Add(row);
            }
            list.Children.Add(part);
        }
        window = NewDialog(scale, new StackPanel { Children = { list, ButtonRow(never, ok) } });
        ok.Click += (_, _) => window.Close();
        never.Click += (_, _) => { dismiss = true; window.Close(); };
        return ShowAsync(window, owner, () => dismiss);
    }

    public static Task<string?> PromptAsync(Window? owner, string message, string initialText = "", double scale = 1)
    {
        string? answer = null;
        var input = new TextBox { Text = initialText, Width = 340, Margin = new Thickness(0, 10, 0, 0) };
        var ok = DialogButton("OK", accent: true);
        var cancel = DialogButton("Cancel");
        ok.IsDefault = true;
        cancel.IsCancel = true;
        var window = NewDialog(scale, new StackPanel { Children = { Message(message), input, ButtonRow(ok, cancel) } });
        ok.Click += (_, _) => { answer = input.Text?.Trim(); window.Close(); };
        cancel.Click += (_, _) => window.Close();
        window.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        return ShowAsync(window, owner, () => answer);
    }

    public static async Task<List<KnownDevice>?> PickDevicesAsync(List<KnownDevice> devices, double scale = 1)
    {
        if (devices.Count == 0)
        {
            var ip = await PromptAsync(null, "No Wiim devices found automatically.\nEnter your WiiM device's IP address:", string.Empty, scale);
            return string.IsNullOrWhiteSpace(ip) ? null : [new KnownDevice("WiiM device", ip, string.Empty)];
        }

        List<KnownDevice>? answer = null;
        bool manual = false;
        var boxes = devices.Select(d => new CheckBox { Content = $"{d.Name} ({d.Ip})", IsChecked = true, Margin = new Thickness(8, 2) }).ToList();
        var items = new StackPanel();
        foreach (var box in boxes) items.Children.Add(box);
        var list = new Border
        {
            Width = 360, MaxHeight = 240, Margin = new Thickness(0, 10, 0, 0), Background = Palette.Input, CornerRadius = new CornerRadius(8),
            Padding = new Thickness(4), Child = new ScrollViewer { Content = items }
        };
        var ok = DialogButton("OK", accent: true);
        var enterManually = DialogButton("Enter manually");
        var cancel = DialogButton("Cancel");
        ok.IsDefault = true;
        cancel.IsCancel = true;
        var buttons = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(enterManually);
        var right = ButtonRow(ok, cancel);
        right.Margin = new Thickness(0);
        Grid.SetColumn(right, 1);
        buttons.Children.Add(right);
        var window = NewDialog(scale, new StackPanel { Children = { Message("Select your Wiim devices:"), list, buttons } });
        ok.Click += (_, _) =>
        {
            var chosen = devices.Where((_, i) => boxes[i].IsChecked == true).ToList();
            if (chosen.Count == 0) return;
            answer = chosen;
            window.Close();
        };
        enterManually.Click += (_, _) => { manual = true; window.Close(); };
        cancel.Click += (_, _) => window.Close();
        await ShowAsync(window, null, () => true);

        if (!manual) return answer;
        var manualIp = await PromptAsync(null, "Enter your WiiM device's IP address:", string.Empty, scale);
        return string.IsNullOrWhiteSpace(manualIp) ? null : [new KnownDevice("WiiM device", manualIp, string.Empty)];
    }
}
