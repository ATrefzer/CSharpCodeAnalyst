using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace CSharpCodeAnalyst.DsmMatrix.View;

/// <summary>A formatted line of text, ready to be drawn.</summary>
/// <param name="CenterLine">Distance from the top to the middle of the capital letters and digits.</param>
internal sealed record DsmText(Drawing Drawing, double Width, double CenterLine)
{
    public void Draw(DrawingContext dc, double left, double centerY)
    {
        DrawTransformed(dc, new Matrix(1, 0, 0, 1, left, centerY - CenterLine));
    }

    /// <summary>Draws the text from top to bottom.</summary>
    public void DrawRotated(DrawingContext dc, double centerX, double top)
    {
        DrawTransformed(dc, new Matrix(0, 1, -1, 0, centerX + CenterLine, top));
    }

    private void DrawTransformed(DrawingContext dc, Matrix matrix)
    {
        var transform = new MatrixTransform(matrix);
        transform.Freeze();
        dc.PushTransform(transform);
        dc.DrawDrawing(Drawing);
        dc.Pop();
    }
}

/// <summary>
///     Formatting text is by far the most expensive part of drawing the matrix, and scrolling and zooming draw
///     the same texts over and over. So every text is formatted once and kept as a drawing.
/// </summary>
internal sealed class DsmTextCache(double fontSize, double pixelsPerDip)
{
    /// <summary>Less than this leaves no room for a character and the ellipsis.</summary>
    private const double MinWidth = 20;

    /// <summary>Only there to bound the memory, for example while the row header is resized again and again.</summary>
    private const int MaxEntries = 50_000;

    private static readonly Typeface Typeface = new("Segoe UI");
    private readonly Dictionary<(string Text, double MaxWidth, Brush Brush), DsmText> _texts = [];

    public DsmText Get(string text, Brush? brush = null)
    {
        return GetOrCreate((text, double.PositiveInfinity, brush ?? DsmPalette.Text));
    }

    /// <summary>Shortens the text with an ellipsis if necessary. Null if there is no room for any text.</summary>
    public DsmText? Get(string text, double maxWidth, Brush? brush = null)
    {
        return maxWidth < MinWidth ? null : GetOrCreate((text, maxWidth, brush ?? DsmPalette.Text));
    }

    private DsmText GetOrCreate((string Text, double MaxWidth, Brush Brush) key)
    {
        if (_texts.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (_texts.Count >= MaxEntries)
        {
            _texts.Clear();
        }

        return _texts[key] = Create(key.Text, key.MaxWidth, key.Brush);
    }

    private DsmText Create(string text, double maxWidth, Brush brush)
    {
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface,
            fontSize, brush, pixelsPerDip);

        if (!double.IsPositiveInfinity(maxWidth))
        {
            formatted.MaxTextWidth = maxWidth;
            formatted.MaxLineCount = 1;
            formatted.Trimming = TextTrimming.CharacterEllipsis;
        }

        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            dc.DrawText(formatted, new Point(0, 0));
        }

        drawing.Freeze();

        var centerLine = formatted.Baseline - Typeface.CapsHeight * fontSize / 2;
        return new DsmText(drawing, formatted.WidthIncludingTrailingWhitespace, centerLine);
    }
}
