using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const int VisitedLimit = 50;
        private readonly Dictionary<Control, Func<bool>> _pageBacks = [];
        private readonly List<Control> _visited = [];
        private Control? _menuPage;
        private bool _goingBack;

        private void HookMouseBack() => AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!IsMouseBack(this, e) || OnPopupLayer(e.Source as Visual)) return;
            e.Handled = true;
            GoBack();
        }, RoutingStrategies.Tunnel);

        private bool OnPopupLayer(Visual? source) =>
            source != null && source != _scaler && !_scaler.IsVisualAncestorOf(source) && !source.IsVisualAncestorOf(_scaler);

        private static bool IsMouseBack(TopLevel window, PointerPressedEventArgs e)
        {
            var point = e.GetCurrentPoint(window).Properties;
            return point.PointerUpdateKind == PointerUpdateKind.XButton1Pressed && !point.IsLeftButtonPressed;
        }

        private void NoteMenuPage(Control page)
        {
            if (page == _menuPage || !_pages.Any(p => p.Page == page)) return;
            if (_menuPage != null && !_goingBack)
            {
                _visited.Add(_menuPage);
                if (_visited.Count > VisitedLimit) _visited.RemoveAt(0);
            }
            _menuPage = page;
        }

        private void GoBack()
        {
            if (_npIp != null && _npWindow == null)
            {
                if (!CloseNowPlayingSettings()) HideNowPlayingView();
                return;
            }
            if (_content.Children.FirstOrDefault(p => p.IsVisible) is { } shown && _pageBacks.TryGetValue(shown, out var stepBack) && stepBack()) return;
            while (_visited.Count > 0)
            {
                var previous = _visited[^1];
                _visited.RemoveAt(_visited.Count - 1);
                if (previous == _menuPage || !_pages.Any(p => p.Page == previous && p.Item.IsVisible)) continue;
                _goingBack = true;
                try { ShowPage(previous); }
                finally { _goingBack = false; }
                return;
            }
        }
    }
}
