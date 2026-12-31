using Avalonia;
using Avalonia.Controls;

namespace WiimControl;

sealed class TilePanel : Panel
{
    internal const double TileWidth = 190;
    private const int MinColumns = 2, OpenWidthColumns = 5;

    internal static int ColumnsFor(double width) =>
        double.IsFinite(width) ? Math.Max(MinColumns, (int)(width / TileWidth)) : OpenWidthColumns;

    protected override Size MeasureOverride(Size availableSize)
    {
        int columns = ColumnsFor(availableSize.Width);
        double cell = double.IsFinite(availableSize.Width) ? availableSize.Width / columns : TileWidth;
        foreach (var child in Children) child.Measure(new Size(cell, double.PositiveInfinity));
        double height = 0;
        for (int first = 0; first < Children.Count; first += columns) height += RowHeight(first, columns);
        return new Size(cell * columns, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        int columns = ColumnsFor(finalSize.Width);
        double cell = finalSize.Width / columns, top = 0;
        for (int first = 0; first < Children.Count; first += columns)
        {
            double height = RowHeight(first, columns);
            for (int i = first; i < Math.Min(first + columns, Children.Count); i++)
                Children[i].Arrange(new Rect((i - first) * cell, top, cell, height));
            top += height;
        }
        return finalSize;
    }

    private double RowHeight(int first, int columns)
    {
        double height = 0;
        for (int i = first; i < Math.Min(first + columns, Children.Count); i++) height = Math.Max(height, Children[i].DesiredSize.Height);
        return height;
    }
}

sealed class SquarePanel : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        double side = double.IsFinite(availableSize.Width) ? availableSize.Width : TilePanel.TileWidth;
        var square = new Size(side, side);
        foreach (var child in Children) child.Measure(square);
        return square;
    }
}
