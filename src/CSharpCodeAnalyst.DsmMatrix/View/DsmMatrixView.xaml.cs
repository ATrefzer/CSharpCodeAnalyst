using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using CSharpCodeAnalyst.DsmMatrix.Layout;
using CSharpCodeAnalyst.DsmMatrix.Model;

namespace CSharpCodeAnalyst.DsmMatrix.View;

/// <summary>
///     A dependency structure matrix. Set a <see cref="DsmMatrixViewModel" /> as the <c>DataContext</c>. How to
///     read and operate it is described in Documentation/dsm-tutorial.md, Appendix A.
/// </summary>
public partial class DsmMatrixView
{
    private const double DefaultRowHeaderWidth = 400;

    /// <summary>
    ///     How much of the view a header may take at most. The headers grow with the zoom, and without a limit
    ///     they would leave no room for the cells.
    /// </summary>
    private const double MaxHeaderShare = 0.5;

    /// <summary>
    ///     How much of the visible area one notch of the wheel scrolls. A fixed number of rows would hardly move
    ///     a matrix that is zoomed out.
    /// </summary>
    private const double WheelStep = 0.15;

    /// <summary>Width of the row header at a zoom of 1.</summary>
    private double _rowHeaderWidth = DefaultRowHeaderWidth;

    private DsmMatrixViewModel? _viewModel;

    /// <summary>
    ///     The part of a cell that was scrolled but not shown yet. Touchpads send many events that are much
    ///     smaller than the notch of a mouse wheel.
    /// </summary>
    private double _wheelRemainder;

    private ScrollBar? _wheelBar;

    public DsmMatrixView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        SizeChanged += OnSizeChanged;
    }

    /// <summary>
    ///     Works everywhere in the matrix, including the headers: the wheel scrolls vertically, with shift
    ///     horizontally, and with ctrl it zooms.
    /// </summary>
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        if (_viewModel is null)
        {
            return;
        }

        // Not always exactly one: Windows combines fast notches into one event, touchpads send fractions.
        var notches = (double)e.Delta / Mouse.MouseWheelDeltaForOneLine;
        switch (Keyboard.Modifiers)
        {
            case ModifierKeys.Control:
                _viewModel.ZoomBy(notches);
                break;
            case ModifierKeys.Shift:
                Scroll(HorizontalBar, -notches);
                break;
            default:
                Scroll(VerticalBar, -notches);
                break;
        }

        e.Handled = true;
    }

    /// <summary>Always scrolls a whole number of cells and keeps the rest for the next event.</summary>
    private void Scroll(ScrollBar bar, double notches)
    {
        if (_wheelBar != bar || Math.Sign(_wheelRemainder) != Math.Sign(notches))
        {
            _wheelBar = bar;
            _wheelRemainder = 0;
        }

        var cellsPerNotch = Math.Max(1, Math.Round(WheelStep * bar.ViewportSize / DsmGeometry.Pitch));
        var cells = _wheelRemainder + notches * cellsPerNotch;
        var wholeCells = Math.Truncate(cells);
        _wheelRemainder = cells - wholeCells;
        bar.Value = DsmGeometry.SnapToCell(bar.Value) + wholeCells * DsmGeometry.Pitch;
    }

    /// <summary>
    ///     An element can be collapsed far below its first row, because its arrow stays visible. Its only row
    ///     would then be somewhere above.
    /// </summary>
    private void OnElementToggled(DsmElement element)
    {
        if (_viewModel?.Layout.FindHeader(element) is { } header)
        {
            VerticalBar.Value = Math.Min(VerticalBar.Value, header.FirstRow * DsmGeometry.Pitch);
        }
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            UpdateHeaderSizes();
        }
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            PropertyChangedEventManager.RemoveHandler(_viewModel, OnViewModelPropertyChanged, string.Empty);
            WeakEventManager<DsmMatrixViewModel, EventArgs>.RemoveHandler(_viewModel, nameof(DsmMatrixViewModel.SearchRequested), OnSearchRequested);
        }

        _viewModel = e.NewValue as DsmMatrixViewModel;
        if (_viewModel is null)
        {
            return;
        }

        PropertyChangedEventManager.AddHandler(_viewModel, OnViewModelPropertyChanged, string.Empty);
        WeakEventManager<DsmMatrixViewModel, EventArgs>.AddHandler(_viewModel, nameof(DsmMatrixViewModel.SearchRequested), OnSearchRequested);
        HorizontalBar.Value = 0;
        VerticalBar.Value = 0;
        UpdateHeaderSizes();
        UpdateScrollBars();
        UpdateCrosshair();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DsmMatrixViewModel.Zoom):
                UpdateHeaderSizes();
                UpdateScrollBars();
                UpdateCrosshair();
                break;
            case nameof(DsmMatrixViewModel.Layout):
                UpdateScrollBars();
                UpdateCrosshair();
                break;
            case nameof(DsmMatrixViewModel.HoveredRow):
            case nameof(DsmMatrixViewModel.HoveredColumn):
            case nameof(DsmMatrixViewModel.SelectedRow):
            case nameof(DsmMatrixViewModel.SelectedColumn):
                UpdateCrosshair();
                break;
            case nameof(DsmMatrixViewModel.CurrentMatch):
                ScrollToCurrentMatch();
                break;
        }
    }

    private void OnSearchRequested(object? sender, EventArgs e)
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private void OnClearSearch(object sender, RoutedEventArgs e)
    {
        ClearSearch();
    }

    /// <summary>Starts with the box and not with the view model, which does not know text that still waits for the delay.</summary>
    private void ClearSearch()
    {
        SearchBox.Clear();
        CommitSearchText();
    }

    private void CommitSearchText()
    {
        SearchBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
    }

    private void OnSearchBoxKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                CommitSearchText();
                var command = Keyboard.Modifiers == ModifierKeys.Shift ? _viewModel?.PreviousMatchCommand : _viewModel?.NextMatchCommand;
                command?.Execute(null);
                e.Handled = true;
                break;
            case Key.Escape:
                ClearSearch();
                e.Handled = true;
                break;
        }
    }

    /// <summary>Row and column of an element are both of interest, so both headers become visible.</summary>
    private void ScrollToCurrentMatch()
    {
        if (_viewModel?.Layout.FindHeader(_viewModel.CurrentMatch) is { } header)
        {
            ScrollIntoView(VerticalBar, header.FirstRow);
            ScrollIntoView(HorizontalBar, header.FirstRow);
        }
    }

    /// <summary>Does not move what is already visible, otherwise puts it in the middle.</summary>
    private static void ScrollIntoView(ScrollBar bar, int index)
    {
        var start = index * DsmGeometry.Pitch;
        var offset = DsmGeometry.SnapToCell(bar.Value);
        if (start < offset || start + DsmGeometry.Pitch > offset + bar.ViewportSize)
        {
            bar.Value = DsmGeometry.SnapToCell(start - (bar.ViewportSize - DsmGeometry.Pitch) / 2);
        }
    }

    private void OnCellsAreaSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateScrollBars();
    }

    private void OnCrosshairSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateCrosshair();
    }

    /// <summary>
    ///     The first visible row and column are always complete. Dragging the thumb stops anywhere, so the
    ///     surfaces do not take over the value of the scroll bar directly.
    /// </summary>
    private void OnScrolled(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        var horizontalOffset = DsmGeometry.SnapToCell(HorizontalBar.Value);
        var verticalOffset = DsmGeometry.SnapToCell(VerticalBar.Value);
        ColumnHeaders.HorizontalOffset = horizontalOffset;
        RowHeaders.VerticalOffset = verticalOffset;
        Cells.HorizontalOffset = horizontalOffset;
        Cells.VerticalOffset = verticalOffset;
        UpdateCrosshair();
    }

    private void OnSplitterDragCompleted(object sender, DragCompletedEventArgs e)
    {
        // A click without a movement must not take over a width that is only smaller because of the limit.
        if (!e.Canceled && e.HorizontalChange != 0)
        {
            _rowHeaderWidth = RowHeaderColumn.Width.Value / (_viewModel?.Zoom ?? 1.0);
        }
    }

    private void UpdateHeaderSizes()
    {
        // Zero before the first layout.
        if (ActualWidth > 0 && ActualHeight > 0)
        {
            RowHeaderColumn.MaxWidth = ActualWidth * MaxHeaderShare;
            ColumnHeaders.MaxHeight = ActualHeight * MaxHeaderShare;
        }

        RowHeaderColumn.Width = new GridLength(_rowHeaderWidth * _viewModel!.Zoom);
    }

    private void UpdateCrosshair()
    {
        if (_viewModel is not null)
        {
            Crosshair.Update(_viewModel, Cells.HorizontalOffset, Cells.VerticalOffset);
        }
    }

    /// <summary>The scroll bars work in content units, so zooming keeps the first visible row and column.</summary>
    private void UpdateScrollBars()
    {
        if (_viewModel is null)
        {
            return;
        }

        // The space for the cells and the scroll bars together does not depend on which bars are visible now. A
        // scroll bar takes away space, which can make the other one necessary.
        var zoom = _viewModel.Zoom;
        var extent = DsmGeometry.Extent(_viewModel.Layout.Size);
        var width = CellsArea.ActualWidth + VerticalBarColumn.ActualWidth;
        var height = CellsArea.ActualHeight + HorizontalBarRow.ActualHeight;
        var needsVertical = extent * zoom > height;
        var needsHorizontal = extent * zoom > width - (needsVertical ? SystemParameters.VerticalScrollBarWidth : 0);
        needsVertical = needsVertical || (needsHorizontal && extent * zoom > height - SystemParameters.HorizontalScrollBarHeight);

        UpdateScrollBar(HorizontalBar, needsHorizontal, _viewModel.Layout.Size,
            (width - (needsVertical ? SystemParameters.VerticalScrollBarWidth : 0)) / zoom);
        UpdateScrollBar(VerticalBar, needsVertical, _viewModel.Layout.Size,
            (height - (needsHorizontal ? SystemParameters.HorizontalScrollBarHeight : 0)) / zoom);
    }

    private static void UpdateScrollBar(ScrollBar bar, bool isNeeded, int size, double viewport)
    {
        viewport = Math.Max(0, viewport);
        bar.Visibility = isNeeded ? Visibility.Visible : Visibility.Collapsed;
        bar.ViewportSize = viewport;
        bar.LargeChange = viewport;
        bar.SmallChange = DsmGeometry.Pitch;
        bar.Maximum = isNeeded ? DsmGeometry.MaxOffset(size, viewport) : 0;
    }
}
