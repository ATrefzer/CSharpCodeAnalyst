using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using CSharpCodeAnalyst.DsmMatrix.Layout;

namespace CSharpCodeAnalyst.DsmMatrix.View;

/// <summary>
///     A dependency structure matrix. Set a <see cref="DsmMatrixViewModel" /> as the <c>DataContext</c>. How to
///     read and operate it is described in Documentation/dsm-tutorial.md, Appendix A.
/// </summary>
public partial class DsmMatrixView
{
    private const double DefaultRowHeaderWidth = 400;

    /// <summary>
    ///     How much of the visible area one notch of the wheel scrolls. A fixed number of rows would hardly move
    ///     a matrix that is zoomed out.
    /// </summary>
    private const double WheelStep = 0.15;

    /// <summary>Width of the row header at a zoom of 1.</summary>
    private double _rowHeaderWidth = DefaultRowHeaderWidth;

    private DsmMatrixViewModel? _viewModel;

    public DsmMatrixView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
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

        var direction = Math.Sign(e.Delta);
        switch (Keyboard.Modifiers)
        {
            case ModifierKeys.Control:
                _viewModel.ZoomBy(direction);
                break;
            case ModifierKeys.Shift:
                Scroll(HorizontalBar, -direction);
                break;
            default:
                Scroll(VerticalBar, -direction);
                break;
        }

        e.Handled = true;
    }

    /// <summary>One notch of the wheel, always a whole number of cells.</summary>
    private static void Scroll(ScrollBar bar, int direction)
    {
        var step = Math.Max(DsmGeometry.Pitch, DsmGeometry.SnapToCell(WheelStep * bar.ViewportSize));
        bar.Value = DsmGeometry.SnapToCell(bar.Value) + direction * step;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            PropertyChangedEventManager.RemoveHandler(_viewModel, OnViewModelPropertyChanged, string.Empty);
        }

        _viewModel = e.NewValue as DsmMatrixViewModel;
        if (_viewModel is null)
        {
            return;
        }

        PropertyChangedEventManager.AddHandler(_viewModel, OnViewModelPropertyChanged, string.Empty);
        HorizontalBar.Value = 0;
        VerticalBar.Value = 0;
        UpdateRowHeaderWidth();
        UpdateScrollBars();
        UpdateCrosshair();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DsmMatrixViewModel.Zoom):
                UpdateRowHeaderWidth();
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
        _rowHeaderWidth = RowHeaderColumn.Width.Value / (_viewModel?.Zoom ?? 1.0);
    }

    private void UpdateRowHeaderWidth()
    {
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

        // A scroll bar takes away space, which can make the other one necessary.
        var zoom = _viewModel.Zoom;
        var extent = DsmGeometry.Extent(_viewModel.Layout.Size);
        var width = CellsArea.ActualWidth;
        var height = CellsArea.ActualHeight;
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
