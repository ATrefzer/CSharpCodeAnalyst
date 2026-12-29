using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CSharpCodeAnalyst.DsmMatrix.Layout;
using CSharpCodeAnalyst.DsmMatrix.Model;

namespace CSharpCodeAnalyst.DsmMatrix.View;

/// <summary>
///     The tree at the left: a row for every collapsed element, a vertical strip for every expanded one.
/// </summary>
internal sealed class DsmRowHeaderSurface() : DsmSurface(FontSize)
{
    private const double FontSize = 14;

    /// <summary>Space for the arrow, before the name begins.</summary>
    private const double ArrowSpace = 20;

    private const double IndicatorWidth = 7;

    /// <summary>Distance between the number and the right border, leaves room for the indicator.</summary>
    private const double OrderMargin = 24;

    private const double NameOrderGap = 8;

    /// <summary>The arrow points right, or down when the element is expanded. Drawn from the top left corner.</summary>
    private static readonly Geometry CollapsedArrow = Geometry.Parse("M 4,4 L 12,8.5 L 4,13 Z");

    private static readonly Geometry ExpandedArrow = Geometry.Parse("M 3,5 L 12,5 L 7.5,13 Z");

    protected override void OnViewModelChanged(string? propertyName)
    {
        if (propertyName is nameof(DsmMatrixViewModel.Layout) or nameof(DsmMatrixViewModel.Zoom) or nameof(DsmMatrixViewModel.SelectedRow))
        {
            InvalidateVisual();
        }
    }

    protected override Size GetContentSize(DsmLayout layout)
    {
        return new Size(double.PositiveInfinity, layout.Size * DsmGeometry.Pitch);
    }

    protected override void Render(DrawingContext dc, DsmMatrixViewModel viewModel)
    {
        var layout = viewModel.Layout;
        var (firstRow, endRow) = DsmGeometry.VisibleRange(VerticalOffset, VisibleHeight, layout.Size);

        foreach (var header in layout.Headers)
        {
            if (header.FirstRow >= endRow || header.FirstRow + header.RowCount <= firstRow)
            {
                continue;
            }

            var rect = GetHeaderRect(header);
            if (rect.IsEmpty)
            {
                continue;
            }

            var isSelected = viewModel.SelectedRow == header.Element;
            dc.DrawRectangle(DsmPalette.GetDepthBrush(header.Element.Level, isSelected), null, rect);

            if (header.IsExpanded)
            {
                DrawStrip(dc, header, rect);
            }
            else
            {
                DrawRow(dc, header, rect, viewModel.GetRelationToSelectedRow(header.Element));
            }

            if (header.IsExpandable)
            {
                dc.PushTransform(new TranslateTransform(rect.X, rect.Y));
                dc.DrawGeometry(DsmPalette.Text, null, header.IsExpanded ? ExpandedArrow : CollapsedArrow);
                dc.Pop();
            }
        }
    }

    protected override void HoverAt(DsmMatrixViewModel viewModel, Point position)
    {
        var element = FindHeader(position)?.Element;
        viewModel.Hover(viewModel.Layout.FindIndex(element), null);
        UpdateToolTip(element, () => new DsmElementToolTip(element!));
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);

        var position = GetContentPosition(e);
        if (ViewModel is null || FindHeader(position) is not { } header)
        {
            return;
        }

        var rect = GetHeaderRect(header);
        var isOnArrow = position.X < rect.X + ArrowSpace && position.Y < rect.Y + DsmGeometry.CellSize;
        if (e.ChangedButton == MouseButton.Left && isOnArrow)
        {
            ViewModel.ToggleExpanded(header.Element, Keyboard.Modifiers == ModifierKeys.Shift);
        }

        ViewModel.Select(header.Element, null);
    }

    private static void DrawText(DrawingContext dc, DsmText? text, double left, double centerY)
    {
        text?.Draw(dc, left, centerY);
    }

    private void DrawStrip(DrawingContext dc, DsmHeader header, Rect rect)
    {
        var name = Texts.Get(DsmMatrixViewModel.GetDisplayName(header.Element), rect.Height - ArrowSpace);
        name?.DrawRotated(dc, rect.X + rect.Width / 2, rect.Y + ArrowSpace);
    }

    private void DrawRow(DrawingContext dc, DsmHeader header, Rect rect, DsmRelation relation)
    {
        var centerY = rect.Y + rect.Height / 2;

        var order = Texts.Get(header.Element.Order.ToString(CultureInfo.InvariantCulture));
        var orderLeft = rect.Right - OrderMargin - order.Width;
        if (orderLeft > rect.X)
        {
            order.Draw(dc, orderLeft, centerY);
        }

        var nameLeft = rect.X + ArrowSpace;
        DrawText(dc, Texts.Get(DsmMatrixViewModel.GetDisplayName(header.Element), orderLeft - NameOrderGap - nameLeft), nameLeft, centerY);

        var indicator = relation switch
        {
            DsmRelation.Consumer => DsmPalette.Consumer,
            DsmRelation.Provider => DsmPalette.Provider,
            DsmRelation.Consumer | DsmRelation.Provider => DsmPalette.Cycle,
            _ => null
        };

        if (indicator is not null && rect.Width > IndicatorWidth)
        {
            dc.DrawRectangle(indicator, null, new Rect(rect.Right - IndicatorWidth, rect.Y, IndicatorWidth, rect.Height));
        }
    }

    /// <summary>Every level is indented by one cell. Rows extend to the right border, strips are one cell wide.</summary>
    private Rect GetHeaderRect(DsmHeader header)
    {
        var left = DsmGeometry.CellStart(header.Element.Level);
        var width = Math.Min(VisibleWidth - left, header.IsExpanded ? DsmGeometry.CellSize : double.PositiveInfinity);
        var height = header.RowCount * DsmGeometry.Pitch - DsmGeometry.Gap;
        return width <= 0 ? Rect.Empty : new Rect(left, DsmGeometry.CellStart(header.FirstRow), width, height);
    }

    private DsmHeader? FindHeader(Point position)
    {
        var layout = ViewModel!.Layout;
        if (position.X < 0 || DsmGeometry.IndexAt(position.Y, layout.Size) is not { } row)
        {
            return null;
        }

        // Left of the row are the strips of its ancestors, one for every level.
        var element = layout.Rows[row].Element;
        var level = (int)(position.X / DsmGeometry.Pitch);
        while (element.Level > level)
        {
            element = element.Parent!;
        }

        return layout.FindHeader(element);
    }
}
