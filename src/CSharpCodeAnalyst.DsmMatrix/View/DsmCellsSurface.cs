using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CSharpCodeAnalyst.DsmMatrix.Layout;

namespace CSharpCodeAnalyst.DsmMatrix.View;

/// <summary>
///     The cells. Hover and selection are not drawn here but by <see cref="DsmCrosshair" />, so moving the mouse
///     never redraws them.
/// </summary>
internal sealed class DsmCellsSurface() : DsmSurface(FontSize)
{
    /// <summary>Small enough for four digits in a cell.</summary>
    private const double FontSize = 10;

    /// <summary>Below this size on screen the numbers are illegible and the cells are filled instead.</summary>
    private const double MinReadableFontSize = 7;

    /// <summary>
    ///     Below this width on screen the lines between the cells are no longer visible as lines. They would only
    ///     make the filled cells paler.
    /// </summary>
    private const double MinVisibleGap = 0.5;

    private const int LargestWeight = 9999;
    private const string LargerWeightText = ">9K";

    protected override void OnViewModelChanged(string? propertyName)
    {
        if (propertyName is nameof(DsmMatrixViewModel.Layout) or nameof(DsmMatrixViewModel.Zoom))
        {
            InvalidateVisual();
        }
    }

    protected override Size GetContentSize(DsmLayout layout)
    {
        return new Size(layout.Size * DsmGeometry.Pitch, layout.Size * DsmGeometry.Pitch);
    }

    protected override void Render(DrawingContext dc, DsmMatrixViewModel viewModel)
    {
        var layout = viewModel.Layout;
        var (firstRow, endRow) = DsmGeometry.VisibleRange(VerticalOffset, VisibleHeight, layout.Size);
        var (firstColumn, endColumn) = DsmGeometry.VisibleRange(HorizontalOffset, VisibleWidth, layout.Size);
        var visible = GetBlockRect(firstColumn, endColumn - firstColumn, firstRow, endRow - firstRow);

        dc.DrawRectangle(DsmPalette.EmptyCell, null, visible);
        DrawBlocks(dc, layout, firstRow, endRow, firstColumn, endColumn);

        var showNumbers = viewModel.Zoom * FontSize >= MinReadableFontSize;
        for (var row = firstRow; row < endRow; row++)
        {
            foreach (var cell in GetVisibleCells(layout.GetCells(row), firstColumn, endColumn))
            {
                if (cell.IsCyclic || !showNumbers)
                {
                    dc.DrawRectangle(cell.IsCyclic ? DsmPalette.Cycle : DsmPalette.Text, null, GetCellRect(cell.Column, row));
                }
            }
        }

        if (viewModel.Zoom * DsmGeometry.Gap >= MinVisibleGap)
        {
            DrawGrid(dc, visible, firstRow, endRow, firstColumn, endColumn);
        }

        if (!showNumbers)
        {
            return;
        }

        for (var row = firstRow; row < endRow; row++)
        {
            foreach (var cell in GetVisibleCells(layout.GetCells(row), firstColumn, endColumn))
            {
                DrawWeight(dc, cell, row);
            }
        }
    }

    protected override void HoverAt(DsmMatrixViewModel viewModel, Point position)
    {
        var (row, column) = GetCell(viewModel, position);
        viewModel.Hover(row, column);

        if (row is not null && column is not null)
        {
            var provider = viewModel.Layout.Rows[row.Value].Element;
            var consumer = viewModel.Layout.Rows[column.Value].Element;
            UpdateToolTip((provider, consumer), () => new DsmCellToolTip(consumer, provider, viewModel.GetWeight(consumer, provider)));
        }
    }

    /// <summary>Any button selects, so the context menu always belongs to the cell below the mouse.</summary>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (ViewModel is null)
        {
            return;
        }

        var (row, column) = GetCell(ViewModel, GetContentPosition(e));
        var rows = ViewModel.Layout.Rows;
        ViewModel.Select(row is null ? null : rows[row.Value].Element, column is null ? null : rows[column.Value].Element);
    }

    private static (int? Row, int? Column) GetCell(DsmMatrixViewModel viewModel, Point position)
    {
        var size = viewModel.Layout.Size;
        return (DsmGeometry.IndexAt(position.Y, size), DsmGeometry.IndexAt(position.X, size));
    }

    /// <summary>The shaded squares of the expanded elements, and the diagonal.</summary>
    private static void DrawBlocks(DrawingContext dc, DsmLayout layout, int firstRow, int endRow, int firstColumn, int endColumn)
    {
        foreach (var header in layout.Headers)
        {
            // The square of the expanded root would be the whole matrix.
            if (header is { IsExpanded: true, Element.IsRoot: true })
            {
                continue;
            }

            var end = header.FirstRow + header.RowCount;
            if (header.FirstRow < endRow && end > firstRow && header.FirstRow < endColumn && end > firstColumn)
            {
                dc.DrawRectangle(DsmPalette.GetDepthBrush(header.Element.Level), null,
                    GetBlockRect(header.FirstRow, header.RowCount, header.FirstRow, header.RowCount));
            }
        }
    }

    private static Rect GetBlockRect(int column, int columnCount, int row, int rowCount)
    {
        return new Rect(
            DsmGeometry.CellStart(column),
            DsmGeometry.CellStart(row),
            Math.Max(0, columnCount * DsmGeometry.Pitch - DsmGeometry.Gap),
            Math.Max(0, rowCount * DsmGeometry.Pitch - DsmGeometry.Gap));
    }

    /// <summary>Lines over everything are much cheaper than one rectangle for every cell.</summary>
    private static void DrawGrid(DrawingContext dc, Rect visible, int firstRow, int endRow, int firstColumn, int endColumn)
    {
        for (var row = firstRow + 1; row < endRow; row++)
        {
            dc.DrawRectangle(DsmPalette.Background, null,
                new Rect(visible.X, DsmGeometry.CellStart(row) - DsmGeometry.Gap, visible.Width, DsmGeometry.Gap));
        }

        for (var column = firstColumn + 1; column < endColumn; column++)
        {
            dc.DrawRectangle(DsmPalette.Background, null,
                new Rect(DsmGeometry.CellStart(column) - DsmGeometry.Gap, visible.Y, DsmGeometry.Gap, visible.Height));
        }
    }

    private void DrawWeight(DrawingContext dc, DsmCell cell, int row)
    {
        var text = Texts.Get(cell.Weight > LargestWeight ? LargerWeightText : cell.Weight.ToString(CultureInfo.InvariantCulture));
        var rect = GetCellRect(cell.Column, row);
        text.Draw(dc, rect.X + (rect.Width - text.Width) / 2, rect.Y + rect.Height / 2);
    }

    private static IEnumerable<DsmCell> GetVisibleCells(IReadOnlyList<DsmCell> cells, int firstColumn, int endColumn)
    {
        // Binary search for the first visible cell, they are sorted by column.
        var low = 0;
        var high = cells.Count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (cells[middle].Column < firstColumn)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        for (var i = low; i < cells.Count && cells[i].Column < endColumn; i++)
        {
            yield return cells[i];
        }
    }
}
