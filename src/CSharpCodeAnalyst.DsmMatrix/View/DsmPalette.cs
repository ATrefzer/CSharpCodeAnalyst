using System.Windows.Media;

namespace CSharpCodeAnalyst.DsmMatrix.View;

/// <summary>The colors of the matrix. All brushes are frozen.</summary>
internal static class DsmPalette
{
    /// <summary>
    ///     Selected headers are darkened by a fixed number of channel steps. Multiplying would move light colors
    ///     more than dark ones, so the selection would look different on every level.
    /// </summary>
    private const int SelectionDarkening = 45;

    /// <summary>
    ///     Nesting depth. One cool ramp that gets darker with the depth, so "deeper" can be read without a legend.
    ///     The steps have to be large enough to separate nested blocks. Repeats after four levels.
    /// </summary>
    private static readonly Color[] DepthColors =
    [
        Color.FromRgb(0xD3, 0xDC, 0xE3),
        Color.FromRgb(0xB4, 0xC3, 0xCE),
        Color.FromRgb(0x93, 0xA8, 0xB7),
        Color.FromRgb(0x74, 0x8C, 0x9E)
    ];

    private static readonly Color MatchColor = Color.FromRgb(0xFF, 0xDD, 0x4A);
    private static readonly SolidColorBrush SelectedMatch = Frozen(Darken(MatchColor));

    private static readonly SolidColorBrush[] DepthBrushes = DepthColors.Select(Frozen).ToArray();
    private static readonly SolidColorBrush[] SelectedDepthBrushes = DepthColors.Select(color => Frozen(Darken(color))).ToArray();

    /// <summary>The lines between the cells and the area around the matrix.</summary>
    public static SolidColorBrush Background { get; } = Frozen(Colors.White);

    /// <summary>Light and neutral, so that everything populated stands out.</summary>
    public static SolidColorBrush EmptyCell { get; } = Frozen(Color.FromRgb(0xE4, 0xE7, 0xEA));

    /// <summary>Near-black. Also fills populated cells that are too small for their number.</summary>
    public static SolidColorBrush Text { get; } = Frozen(Color.FromRgb(0x1F, 0x29, 0x33));

    /// <summary>For text on a background that is too dark for <see cref="Text" />.</summary>
    public static SolidColorBrush LightText { get; } = Frozen(Colors.White);

    /// <summary>What you hunt for in a matrix, so it is the only warm color.</summary>
    public static SolidColorBrush Cycle { get; } = Frozen(Color.FromRgb(0xCF, 0x5C, 0x3C));

    /// <summary>A match of the search. The brightest color in the matrix, and far enough from a cycle.</summary>
    public static SolidColorBrush Match { get; } = Frozen(MatchColor);

    public static SolidColorBrush Consumer { get; } = Frozen(Color.FromRgb(0x6F, 0xA8, 0x4B));

    public static SolidColorBrush Provider { get; } = Frozen(Color.FromRgb(0x4A, 0x8D, 0xC4));

    public static SolidColorBrush Separator { get; } = Frozen(Color.FromRgb(0x37, 0x47, 0x4F));

    /// <summary>Translucent, because the crosshair is drawn over the cells. Where two bands cross they add up.</summary>
    public static SolidColorBrush HoverBand { get; } = Frozen(Color.FromArgb(28, 0, 0, 0));

    public static SolidColorBrush SelectionBand { get; } = Frozen(Color.FromArgb(52, 0, 0, 0));

    public static SolidColorBrush GetDepthBrush(int level, bool isSelected = false)
    {
        return (isSelected ? SelectedDepthBrushes : DepthBrushes)[level % DepthColors.Length];
    }

    /// <summary>The background of a header. A match of the search is more important than the depth.</summary>
    public static SolidColorBrush GetHeaderBrush(int level, bool isSelected, bool isMatch)
    {
        if (isMatch)
        {
            return isSelected ? SelectedMatch : Match;
        }

        return GetDepthBrush(level, isSelected);
    }

    /// <summary>The color for text on <see cref="GetHeaderBrush" />. Only the two darkest selected levels need light text.</summary>
    public static SolidColorBrush GetHeaderTextBrush(int level, bool isSelected, bool isMatch)
    {
        return isSelected && !isMatch && level % DepthColors.Length >= 2 ? LightText : Text;
    }

    private static Color Darken(Color color)
    {
        return Color.FromRgb(Darken(color.R), Darken(color.G), Darken(color.B));
    }

    private static byte Darken(byte channel)
    {
        return (byte)Math.Max(0, channel - SelectionDarkening);
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
