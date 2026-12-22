using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double TitleStripHeight = 32;
        private const double SidebarTopPadding = 16;
        private Border? _titleStrip;
        private Panel? _appResizeGrips;
        private PathIcon? _maximizeIcon;
        private Button? _maximizeButton;
        private bool _borderlessHooked;

        private Border BuildTitleStrip()
        {
            Button WindowButton(StreamGeometry geometry, string tip, Action click, out PathIcon icon)
            {
                icon = new PathIcon { Data = geometry, Width = 14, Height = 14, Foreground = Palette.Text };
                var button = new Button
                {
                    Content = icon, Width = 46, Height = TitleStripHeight, Padding = new Thickness(0), CornerRadius = new CornerRadius(0),
                    Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
                };
                button.Classes.Add("icon");
                ToolTip.SetTip(button, tip);
                button.Click += (_, _) => click();
                return button;
            }
            var minimize = WindowButton(Icons.WindowMinimize, "Minimize", () => WindowState = WindowState.Minimized, out _);
            _maximizeButton = WindowButton(Icons.WindowMaximize, "Maximize", ToggleMaximized, out var maximizeIcon);
            _maximizeIcon = maximizeIcon;
            var close = WindowButton(Icons.Close, "Close", CloseFromStrip, out _);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { minimize, _maximizeButton, close } };
            var strip = new Border { Height = TitleStripHeight, Background = Brushes.Transparent, IsVisible = false, Child = buttons };
            strip.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(strip).Properties.IsLeftButtonPressed) return;
                if (e.Source is Visual source && (source as Button ?? source.FindAncestorOfType<Button>()) != null) return;
                if (e.ClickCount == 2) ToggleMaximized();
                else if (WindowState != WindowState.FullScreen) BeginMoveDrag(e);
            };
            _titleStrip = strip;
            return strip;
        }

        private void ToggleMaximized()
        {
            if (WindowState == WindowState.FullScreen) return;
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        private void CloseFromStrip()
        {
            if (_npWindow != null) Hide();
            else Close();
        }

        private void ApplyBorderless()
        {
            if (!_borderlessHooked)
            {
                _borderlessHooked = true;
                PropertyChanged += (_, e) =>
                {
                    if (e.Property != WindowStateProperty) return;
                    ApplyBorderless();
                    UpdateScreenAwake();
                };
            }
            bool on = _owner.BorderlessWindow;
            WindowDecorations = on ? WindowDecorations.None : WindowDecorations.Full;
            bool fullScreen = WindowState == WindowState.FullScreen;
            if (_titleStrip != null) _titleStrip.IsVisible = on && !fullScreen;
            if (_appResizeGrips != null) _appResizeGrips.IsVisible = on && WindowState == WindowState.Normal;
            if (_sidebar != null) _sidebar.Padding = new Thickness(12, on && !fullScreen ? TitleStripHeight : SidebarTopPadding, 12, SidebarTopPadding);
            bool maximized = WindowState == WindowState.Maximized;
            if (_maximizeIcon != null) _maximizeIcon.Data = maximized ? Icons.WindowRestore : Icons.WindowMaximize;
            if (_maximizeButton != null) ToolTip.SetTip(_maximizeButton, maximized ? "Restore" : "Maximize");
        }
    }
}
