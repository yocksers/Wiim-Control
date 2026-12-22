using Avalonia.Controls;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private readonly Dictionary<Border, (Border Layer, Border Content)> _npShadowSlots = [];

        private (Border Layer, Border Content) ShadowSlot(Border box)
        {
            if (_npShadowSlots.TryGetValue(box, out var slot)) return slot;
            var layer = new Border { CornerRadius = box.CornerRadius, IsHitTestVisible = false, IsVisible = false, CacheMode = new BitmapCache() };
            var content = new Border { CornerRadius = box.CornerRadius, Child = box.Child };
            box.Child = new Panel { Children = { layer, content } };
            box.BoxShadow = default;
            return _npShadowSlots[box] = (layer, content);
        }

        private Border ShadowedBox(Border box, BoxShadows shadow, Control child)
        {
            ShowBoxShadow(box, shadow);
            SetBoxContent(box, child);
            return box;
        }

        private void ShowBoxShadow(Border box, BoxShadows? shadow)
        {
            var (layer, _) = ShadowSlot(box);
            layer.BoxShadow = shadow ?? default;
            layer.IsVisible = shadow != null;
        }

        private void SetBoxContent(Border box, Control? child)
        {
            var (_, content) = ShadowSlot(box);
            if (content.Child != child) content.Child = child;
        }

        private Control? BoxContent(Border box) => ShadowSlot(box).Content.Child;
    }
}
