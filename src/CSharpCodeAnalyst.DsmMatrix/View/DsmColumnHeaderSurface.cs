using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CSharpCodeAnalyst.DsmMatrix.Layout;

namespace CSharpCodeAnalyst.DsmMatrix.View;

/// <summary>
///     The column headers. Number and name are set like a numbered list, read from top to bottom: the numbers
///     right aligned, all names starting at the same height.
/// </summary>
internal sealed class DsmColumnHeaderSurface() : DsmSurface(HeaderFontSize)
{
    /// <summary>Height with names. Fits the usual assembly names, longer ones are shortened at the end.</summary>
    private const double FullHeight = 240;

    private const double TextMargin = 6;
    private const double OrderNameGap = 8;

    /// <summary>Space between the headers and the first row.</summary>
    private const double BottomMargin = 7;

    /// <summary>Height of the mark for matches of the search inside a collapsed element.</summary>
    private const double MatchMarkHeight = 5;

    /// <summary>Without names there is still room for this number, so the height rarely changes.</summary>
    private const int MinOrder = 9999;

    protected override void OnViewModelChanged(string? propertyName)
    {
        switch (propertyName)
        {
            case nameof(DsmMatrixViewModel.Layout):
            case nameof(DsmMatrixViewModel.Zoom):
            case nameof(DsmMatrixViewModel.ColumnNamesVisible):
                InvalidateMeasure();
                InvalidateVisual();
                break;
            case nameof(DsmMatrixViewModel.SelectedColumn):
            case nameof(DsmMatrixViewModel.Search):
                InvalidateVisual();
                break;
        }
    }

    protected override Size GetContentSize(DsmLayout layout)
    {
        return new Size(layout.Size * DsmGeometry.Pitch, double.PositiveInfinity);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (ViewModel is null || ViewModel.Layout.Size == 0)
        {
            return new Size(0, 0);
        }

        // The view limits the height, a high zoom would leave no room for the cells.
        return new Size(0, Math.Min((GetHeaderHeight(ViewModel) + BottomMargin) * ViewModel.Zoom, availableSize.Height));
    }

    protected override void Render(DrawingContext dc, DsmMatrixViewModel viewModel)
    {
        var rows = viewModel.Layout.Rows;
        var (first, end) = DsmGeometry.VisibleRange(HorizontalOffset, VisibleWidth, rows.Count);

        // Less than the full height when the view limits it.
        var height = Math.Max(0, Math.Min(GetHeaderHeight(viewModel), Math.Round(VisibleHeight - BottomMargin, 3)));
        var showText = IsHeaderTextReadable(viewModel);
        var orderWidth = GetOrderWidth(viewModel.Layout);
        var nameTop = TextMargin + orderWidth + OrderNameGap;

        for (var column = first; column < end; column++)
        {
            var element = rows[column].Element;
            var rect = new Rect(DsmGeometry.CellStart(column), 0, DsmGeometry.CellSize, height);
            var center = rect.X + rect.Width / 2;

            var isSelected = viewModel.SelectedColumn == element;
            var isMatch = viewModel.Search.IsMatch(element);
            dc.DrawRectangle(DsmPalette.GetHeaderBrush(element.Level, isSelected, isMatch), null, rect);
            if (!isMatch && viewModel.Search.CountInside(element) > 0)
            {
                dc.DrawRectangle(DsmPalette.Match, null, new Rect(rect.X, Math.Max(0, height - MatchMarkHeight), rect.Width, MatchMarkHeight));
            }

            if (!showText)
            {
                continue;
            }

            var textBrush = DsmPalette.GetHeaderTextBrush(element.Level, isSelected, isMatch);
            var order = Texts.Get(element.Order.ToString(CultureInfo.InvariantCulture), textBrush);
            order.DrawRotated(dc, center, TextMargin + orderWidth - order.Width);

            if (viewModel.ColumnNamesVisible)
            {
                Texts.Get(DsmMatrixViewModel.GetDisplayName(element), height - nameTop - MatchMarkHeight - DsmGeometry.Gap, textBrush)
                    ?.DrawRotated(dc, center, nameTop);
            }
        }
    }

    protected override void HoverAt(DsmMatrixViewModel viewModel, Point position)
    {
        var column = DsmGeometry.IndexAt(position.X, viewModel.Layout.Size);
        viewModel.Hover(null, column);

        if (column is not null)
        {
            var element = viewModel.Layout.Rows[column.Value].Element;
            UpdateToolTip(element, () => new DsmElementToolTip(element));
        }
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (ViewModel is not null)
        {
            var column = DsmGeometry.IndexAt(GetContentPosition(e).X, ViewModel.Layout.Size);
            ViewModel.Select(null, column is null ? null : ViewModel.Layout.Rows[column.Value].Element);
        }
    }

    private double GetHeaderHeight(DsmMatrixViewModel viewModel)
    {
        if (viewModel.ColumnNamesVisible)
        {
            return FullHeight;
        }

        var minWidth = Texts.Get(MinOrder.ToString(CultureInfo.InvariantCulture)).Width;
        return Math.Max(minWidth, GetOrderWidth(viewModel.Layout)) + 2 * TextMargin;
    }
}
