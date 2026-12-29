namespace CSharpCodeAnalyst.DsmMatrix.Layout;

/// <summary>
///     The measures of the matrix and the conversion between positions and indices. All values are content units,
///     that is device independent pixels at a zoom of 1.
/// </summary>
public static class DsmGeometry
{
    public const double CellSize = 24;

    /// <summary>Width of the line between two cells.</summary>
    public const double Gap = 2;

    /// <summary>Distance from one cell to the next.</summary>
    public const double Pitch = CellSize + Gap;

    /// <summary>Empty space behind the last row and column.</summary>
    public const double EndMargin = 20;

    /// <summary>Start of the colored area of a cell, half a gap after the cell begins.</summary>
    public static double CellStart(int index)
    {
        return index * Pitch + Gap / 2;
    }

    /// <summary>The row or column at a position, or null outside of the matrix.</summary>
    public static int? IndexAt(double position, int size)
    {
        var index = Math.Floor(position / Pitch);
        return index >= 0 && index < size ? (int)index : null;
    }

    /// <summary>The start of the nearest row or column.</summary>
    public static double SnapToCell(double position)
    {
        return Math.Round(position / Pitch, MidpointRounding.AwayFromZero) * Pitch;
    }

    /// <summary>The rows or columns that are at least partly visible, <c>End</c> is exclusive.</summary>
    public static (int Start, int End) VisibleRange(double offset, double length, int size)
    {
        var start = Math.Clamp((int)Math.Floor(offset / Pitch), 0, size);
        var end = Math.Clamp((int)Math.Ceiling((offset + length) / Pitch), start, size);
        return (start, end);
    }

    public static double Extent(int size)
    {
        return size * Pitch + EndMargin;
    }

    /// <summary>
    ///     The largest scroll offset. Rounded up to a whole cell, so the last row and column are completely
    ///     visible and the first visible ones are too.
    /// </summary>
    public static double MaxOffset(int size, double viewport)
    {
        return Math.Max(0, Math.Ceiling((Extent(size) - viewport) / Pitch) * Pitch);
    }
}
