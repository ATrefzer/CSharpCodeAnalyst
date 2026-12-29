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
internal sealed class DsmRowHeaderSurface() : DsmSurface(HeaderFontSize)
{
    /// <summary>Space for the arrow, before the name begins.</summary>
    private const double ArrowSpace = 20;

    private const double IndicatorWidth = 7;

    /// <summary>Distance between the number and the right border, leaves room for the indicator.</summary>
    private const double OrderMargin = 24;

    private const double NameOrderGap = 8;

    /// <summary>Space around the number of matches inside a collapsed element.</summary>
    private const double BadgePadding = 6;

    private const double BadgeHeight = 16;

    private static readonly Pen BadgeBorder = CreateBadgeBorder();

    /// <summary>The arrow points right, or down when the element is expanded. Drawn from the top left corner.</summary>
    private static readonly Geometry CollapsedArrow = Geometry.Parse("M 4,4 L 12,8.5 L 4,13 Z");

    private static readonly Geometry ExpandedArrow = Geometry.Parse("M 3,5 L 12,5 L 7.5,13 Z");

    /// <summary>An element was expanded or collapsed with its arrow.</summary>
    public event Action<DsmElement>? Toggled;

    protected override void OnViewModelChanged(string? propertyName)
    {
        if (propertyName is nameof(DsmMatrixViewModel.Layout) or nameof(DsmMatrixViewModel.Zoom) or nameof(DsmMatrixViewModel.SelectedRow)
            or nameof(DsmMatrixViewModel.Search))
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
        var showText = IsHeaderTextReadable(viewModel);
        var orderWidth = GetOrderWidth(layout);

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
            var isMatch = viewModel.Search.IsMatch(header.Element);
            dc.DrawRectangle(DsmPalette.GetHeaderBrush(header.Element.Level, isSelected, isMatch), null, rect);
            var nameRight = rect.Right - OrderMargin - orderWidth - NameOrderGap;
            if (!header.IsExpanded)
            {
                DrawIndicator(dc, rect, viewModel.GetRelationToSelectedRow(header.Element));
                nameRight = DrawBadge(dc, rect, nameRight, viewModel.Search.CountInside(header.Element), showText);
            }

            if (!showText)
            {
                continue;
            }

            var textBrush = DsmPalette.GetHeaderTextBrush(header.Element.Level, isSelected, isMatch);
            if (header.IsExpanded)
            {
                DrawStripText(dc, header, rect, textBrush);
            }
            else
            {
                DrawRowText(dc, header, rect, nameRight, textBrush);
            }

            if (header.IsExpandable)
            {
                dc.PushTransform(new TranslateTransform(rect.X, GetLabelTop(rect)));
                dc.DrawGeometry(textBrush, null, header.IsExpanded ? ExpandedArrow : CollapsedArrow);
                dc.Pop();
            }
        }
    }

    protected override void HoverAt(DsmMatrixViewModel viewModel, Point position)
    {
        var element = FindHeader(position)?.Element;
        viewModel.Hover(viewModel.Layout.FindIndex(element), null);

        if (element is not null)
        {
            UpdateToolTip(element, () => new DsmElementToolTip(element));
        }
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Click(GetContentPosition(e), e.ChangedButton == MouseButton.Left, Keyboard.Modifiers == ModifierKeys.Shift);
    }

    /// <summary>Selects the element at a position, and toggles it if the left button hit its arrow.</summary>
    internal void Click(Point position, bool isLeftButton, bool recursive)
    {
        if (ViewModel is null || FindHeader(position) is not { } header)
        {
            return;
        }

        var rect = GetHeaderRect(header);
        var arrowTop = GetLabelTop(rect);
        var isOnArrow = position.X < rect.X + ArrowSpace && position.Y >= arrowTop && position.Y < arrowTop + DsmGeometry.CellSize;
        if (isLeftButton && isOnArrow && header.IsExpandable)
        {
            ViewModel.ToggleExpanded(header.Element, recursive);
            Toggled?.Invoke(header.Element);
        }

        ViewModel.Select(header.Element, null);
    }

    /// <summary>
    ///     Where the arrow and the name begin. They stay at the upper border when the first row of an expanded
    ///     element is scrolled out of view, otherwise only an empty strip would be left of a large one.
    /// </summary>
    private double GetLabelTop(Rect rect)
    {
        var firstVisible = VerticalOffset + DsmGeometry.CellStart(0);
        return Math.Clamp(firstVisible, rect.Y, rect.Bottom - DsmGeometry.CellSize);
    }

    private void DrawStripText(DrawingContext dc, DsmHeader header, Rect rect, Brush textBrush)
    {
        var top = GetLabelTop(rect) + ArrowSpace;
        var name = Texts.Get(DsmMatrixViewModel.GetDisplayName(header.Element), rect.Bottom - top, textBrush);
        name?.DrawRotated(dc, rect.X + DsmGeometry.CellSize / 2, top);
    }

    private void DrawRowText(DrawingContext dc, DsmHeader header, Rect rect, double nameRight, Brush textBrush)
    {
        var centerY = rect.Y + rect.Height / 2;

        var order = Texts.Get(header.Element.Order.ToString(CultureInfo.InvariantCulture), textBrush);
        var orderLeft = rect.Right - OrderMargin - order.Width;
        if (orderLeft > rect.X + ArrowSpace)
        {
            order.Draw(dc, orderLeft, centerY);
        }

        var nameLeft = rect.X + ArrowSpace;
        Texts.Get(DsmMatrixViewModel.GetDisplayName(header.Element), nameRight - nameLeft, textBrush)
            ?.Draw(dc, nameLeft, centerY);
    }

    /// <summary>Shows how many matches of the search are hidden inside a collapsed element.</summary>
    /// <returns>Where the name has to end.</returns>
    private double DrawBadge(DrawingContext dc, Rect rect, double right, int count, bool showText)
    {
        if (count == 0)
        {
            return right;
        }

        var text = Texts.Get(count.ToString(CultureInfo.InvariantCulture));
        var width = text.Width + 2 * BadgePadding;
        var left = right - width;
        if (left < rect.X + ArrowSpace)
        {
            return right;
        }

        var centerY = rect.Y + rect.Height / 2;
        dc.DrawRoundedRectangle(DsmPalette.Match, BadgeBorder, new Rect(left, centerY - BadgeHeight / 2, width, BadgeHeight), BadgeHeight / 2, BadgeHeight / 2);
        if (showText)
        {
            text.Draw(dc, left + BadgePadding, centerY);
        }

        return left - NameOrderGap;
    }

    private static Pen CreateBadgeBorder()
    {
        var pen = new Pen(DsmPalette.Text, 1);
        pen.Freeze();
        return pen;
    }

    private static void DrawIndicator(DrawingContext dc, Rect rect, DsmRelation relation)
    {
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
