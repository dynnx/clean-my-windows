using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Spruce.App.Pages;

/// <summary>
/// A responsive grid of equal-width cells: as many columns as fit at <see cref="MinItemWidth"/> (at most
/// <see cref="MaxColumns"/>, at least one), every cell in a row as tall as the row's tallest. My Tools uses it for its
/// cards (3 columns at the default window, fewer when narrow) and CPU Parker for its core cells.
/// </summary>
public sealed partial class ToolGrid : Panel
{
    public double MinItemWidth { get; set; } = 260;
    public int MaxColumns { get; set; } = 3;
    public double Spacing { get; set; } = 14;

    private int Columns(double width)
    {
        if (double.IsInfinity(width) || width <= 0) return Math.Max(1, MaxColumns);
        int n = (int)Math.Floor((width + Spacing) / (MinItemWidth + Spacing));
        return Math.Clamp(n, 1, Math.Max(1, MaxColumns));
    }

    private double CellWidth(double width, int columns) =>
        double.IsInfinity(width) ? MinItemWidth : Math.Max(0, (width - (columns - 1) * Spacing) / columns);

    protected override Size MeasureOverride(Size availableSize)
    {
        int cols = Columns(availableSize.Width);
        double cell = CellWidth(availableSize.Width, cols);
        double height = 0;
        int i = 0;
        double rowHeight = 0;
        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            child.Measure(new Size(cell, double.PositiveInfinity));
            rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            if (++i % cols == 0)
            {
                height += rowHeight + Spacing;
                rowHeight = 0;
            }
        }
        if (i % cols != 0) height += rowHeight + Spacing;
        if (i > 0) height -= Spacing;
        double width = double.IsInfinity(availableSize.Width) ? cols * cell + (cols - 1) * Spacing : availableSize.Width;
        return new Size(width, Math.Max(0, height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        int cols = Columns(finalSize.Width);
        double cell = CellWidth(finalSize.Width, cols);
        var visible = Children.Where(c => c.Visibility != Visibility.Collapsed).ToList();
        double y = 0;
        for (int start = 0; start < visible.Count; start += cols)
        {
            var row = visible.Skip(start).Take(cols).ToList();
            double h = row.Max(c => c.DesiredSize.Height);
            for (int k = 0; k < row.Count; k++)
                row[k].Arrange(new Rect(k * (cell + Spacing), y, cell, h));
            y += h + Spacing;
        }
        return finalSize;
    }
}
