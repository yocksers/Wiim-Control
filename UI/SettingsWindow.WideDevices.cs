using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double WideDevicesWidth = 1440;
        private const double SingleCardMaxWidth = 1200;
        private const double WideColumnGap = 14;

        private bool _wideDevices;
        private Grid? _wideGrid;
        private readonly Dictionary<Control, string> _wideUnits = new();

        private void OnDeviceAreaResized(double width)
        {
            bool wide = width - _deviceList.Margin.Left - _deviceList.Margin.Right >= WideDevicesWidth;
            if (wide == _wideDevices) return;
            _wideDevices = wide;
            if (_owner.DeviceLayout != DeviceLayout.Full || _deviceDrag != null) return;
            Dispatcher.UIThread.Post(() =>
            {
                var before = _deviceCards.ToDictionary(c => c.Key, c => CardBounds(c.Value.Card));
                RebuildDeviceCards();
                AnimateCardsFrom(before);
            }, DispatcherPriority.Background);
        }

        private Grid WideDeviceGrid(List<(string Ip, List<Control> Parts)> units)
        {
            _wideGrid ??= new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = WideColumnGap };
            var current = _wideGrid.Children.OfType<StackPanel>().ToList();
            bool same = current.Count == units.Count && current.Zip(units).All(pair =>
                _wideUnits.GetValueOrDefault(pair.First) == pair.Second.Ip && pair.First.Children.SequenceEqual(pair.Second.Parts));
            if (same) return _wideGrid;

            _wideGrid.Children.Clear();
            _wideGrid.RowDefinitions.Clear();
            _wideUnits.Clear();
            for (int i = 0; i < units.Count; i++)
            {
                var unit = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
                foreach (var part in units[i].Parts)
                {
                    if (part.Parent is Panel parent) parent.Children.Remove(part);
                    unit.Children.Add(part);
                }
                if (i % 2 == 0) _wideGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                Grid.SetRow(unit, i / 2);
                Grid.SetColumn(unit, i % 2);
                _wideGrid.Children.Add(unit);
                _wideUnits[unit] = units[i].Ip;
            }
            return _wideGrid;
        }
    }
}
