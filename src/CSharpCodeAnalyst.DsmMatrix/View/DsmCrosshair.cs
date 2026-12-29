using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using CSharpCodeAnalyst.DsmMatrix.Layout;

namespace CSharpCodeAnalyst.DsmMatrix.View;

/// <summary>
///     Marks the hovered and the selected row and column with translucent bands over the cells.
/// </summary>
/// <remarks>
///     A separate layer whose bands are only moved. Drawing the highlight into the cells would redraw the matrix
///     on every mouse move, which is far too slow for a large one.
/// </remarks>
internal sealed class DsmCrosshair : Canvas
{
    private readonly Band _hoveredColumn;
    private readonly Band _hoveredRow;
    private readonly Band _selectedColumn;
    private readonly Band _selectedRow;

    public DsmCrosshair()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        _hoveredColumn = new Band(this, DsmPalette.HoverBand);
        _hoveredRow = new Band(this, DsmPalette.HoverBand);
        _selectedColumn = new Band(this, DsmPalette.SelectionBand);
        _selectedRow = new Band(this, DsmPalette.SelectionBand);
    }

    public void Update(DsmMatrixViewModel viewModel, double horizontalOffset, double verticalOffset)
    {
        var layout = viewModel.Layout;
        var zoom = viewModel.Zoom;
        var width = Math.Clamp((layout.Size * DsmGeometry.Pitch - horizontalOffset) * zoom, 0, ActualWidth);
        var height = Math.Clamp((layout.Size * DsmGeometry.Pitch - verticalOffset) * zoom, 0, ActualHeight);

        PlaceColumn(_hoveredColumn, viewModel.HoveredColumn);
        PlaceColumn(_selectedColumn, layout.FindIndex(viewModel.SelectedColumn));
        PlaceRow(_hoveredRow, viewModel.HoveredRow);
        PlaceRow(_selectedRow, layout.FindIndex(viewModel.SelectedRow));
        return;

        void PlaceColumn(Band band, int? index)
        {
            band.Place(index is null ? null : new Rect(Position(index.Value, horizontalOffset), 0, DsmGeometry.CellSize * zoom, height));
        }

        void PlaceRow(Band band, int? index)
        {
            band.Place(index is null ? null : new Rect(0, Position(index.Value, verticalOffset), width, DsmGeometry.CellSize * zoom));
        }

        double Position(int index, double offset)
        {
            return (DsmGeometry.CellStart(index) - offset) * zoom;
        }
    }

    private sealed class Band
    {
        private readonly TranslateTransform _position = new();
        private readonly Rectangle _rectangle;

        public Band(Canvas canvas, Brush fill)
        {
            _rectangle = new Rectangle { Fill = fill, RenderTransform = _position, Visibility = Visibility.Collapsed };
            canvas.Children.Add(_rectangle);
        }

        public void Place(Rect? area)
        {
            if (area is not { } rect)
            {
                _rectangle.Visibility = Visibility.Collapsed;
                return;
            }

            _position.X = rect.X;
            _position.Y = rect.Y;
            _rectangle.Width = rect.Width;
            _rectangle.Height = rect.Height;
            _rectangle.Visibility = Visibility.Visible;
        }
    }
}
