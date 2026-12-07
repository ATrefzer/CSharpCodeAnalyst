using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace CSharpCodeAnalyst.Analyzers.ArchitecturalRules.Presentation;

/// <summary>
///     Lightweight line-number gutter paired with a non-wrapping <see cref="TextBox" />.
///     Queries the target box's own visible line rects (<see cref="TextBox.GetRectFromCharacterIndex" />),
///     so line numbers stay pixel-aligned across scrolling, DPI scaling, and font metrics without
///     replacing the native <see cref="TextBox" /> (keeping built-in drag &amp; drop, undo, and selection intact).
/// </summary>
public sealed class LineNumberGutter : FrameworkElement
{
    private const int MinDigits = 3;
    private const double LeftPadding = 6.0;
    private const double RightPadding = 8.0;

    private static readonly Brush BackgroundBrush = CreateFrozenBrush(0xF3, 0xF3, 0xF3);
    private static readonly Brush NormalTextBrush = CreateFrozenBrush(0x88, 0x88, 0x88);
    private static readonly Brush ActiveTextBrush = CreateFrozenBrush(0x33, 0x33, 0x33);
    private static readonly Pen DividerPen = CreateFrozenPen(0xDC, 0xDC, 0xDC);

    public static readonly DependencyProperty TargetTextBoxProperty =
        DependencyProperty.Register(
            nameof(TargetTextBox),
            typeof(TextBox),
            typeof(LineNumberGutter),
            new PropertyMetadata(null, OnTargetTextBoxChanged));

    private readonly ScrollChangedEventHandler _scrollChangedHandler;
    private int _lastDigits = MinDigits;
    private bool _renderPending;

    public LineNumberGutter()
    {
        ClipToBounds = true;
        Focusable = false;
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        _scrollChangedHandler = OnTargetScrollChanged;
    }

    public TextBox? TargetTextBox
    {
        get => (TextBox?)GetValue(TargetTextBoxProperty);
        set => SetValue(TargetTextBoxProperty, value);
    }

    private static void OnTargetTextBoxChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var gutter = (LineNumberGutter)d;

        if (e.OldValue is TextBox oldBox)
        {
            gutter.Detach(oldBox);
        }

        if (e.NewValue is TextBox newBox)
        {
            gutter.Attach(newBox);
        }

        gutter.InvalidateMeasure();
        gutter.InvalidateVisual();
    }

    private void Attach(TextBox textBox)
    {
        textBox.TextChanged += OnTargetTextChanged;
        textBox.SelectionChanged += OnTargetVisualInvalidated;
        textBox.SizeChanged += OnTargetVisualInvalidated;
        textBox.Loaded += OnTargetLoaded;
        textBox.AddHandler(ScrollViewer.ScrollChangedEvent, _scrollChangedHandler);
    }

    private void Detach(TextBox textBox)
    {
        textBox.TextChanged -= OnTargetTextChanged;
        textBox.SelectionChanged -= OnTargetVisualInvalidated;
        textBox.SizeChanged -= OnTargetVisualInvalidated;
        textBox.Loaded -= OnTargetLoaded;
        textBox.RemoveHandler(ScrollViewer.ScrollChangedEvent, _scrollChangedHandler);
    }

    private void OnTargetLoaded(object sender, RoutedEventArgs e)
    {
        InvalidateMeasure();
        ScheduleRender();
    }

    private void OnTargetTextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox textBox)
        {
            var digits = GetDigitCount(textBox.Text);
            if (digits != _lastDigits)
            {
                InvalidateMeasure();
            }
        }

        // Wait for layout to update the TextBox's line rects before repainting.
        ScheduleRender();
    }

    private void OnTargetScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        InvalidateVisual();
    }

    private void OnTargetVisualInvalidated(object sender, RoutedEventArgs e)
    {
        InvalidateVisual();
    }

    private void ScheduleRender()
    {
        if (_renderPending)
        {
            return;
        }

        _renderPending = true;
        Dispatcher.InvokeAsync(() =>
        {
            _renderPending = false;
            InvalidateVisual();
        }, DispatcherPriority.Loaded);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var textBox = TargetTextBox;
        var digits = textBox is not null ? GetDigitCount(textBox.Text) : MinDigits;
        _lastDigits = digits;

        var fontFamily = textBox?.FontFamily ?? new FontFamily("Consolas");
        var fontSize = textBox?.FontSize ?? 12.0;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // Measure with SemiBold so active (bolded) line numbers never clip on the left.
        var sample = new FormattedText(
            new string('9', digits),
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(fontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            fontSize,
            ActiveTextBrush,
            dpi);

        var width = Math.Ceiling(LeftPadding + sample.Width + RightPadding);
        return new Size(width, 0);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        dc.DrawRectangle(BackgroundBrush, null, new Rect(0, 0, width, height));
        dc.DrawLine(DividerPen, new Point(width - 0.5, 0), new Point(width - 0.5, height));

        if (TargetTextBox is not { IsLoaded: true } textBox)
        {
            return;
        }

        var lineCount = textBox.LineCount;
        if (lineCount <= 0)
        {
            return;
        }

        var firstVisible = textBox.GetFirstVisibleLineIndex();
        var lastVisible = textBox.GetLastVisibleLineIndex();
        if (firstVisible < 0 || lastVisible < 0)
        {
            return;
        }

        // Extend by one line on each edge so partially scrolled-in lines also get their number.
        var startLine = Math.Max(0, firstVisible - 1);
        var endLine = Math.Min(lineCount - 1, lastVisible + 1);

        var verticalOffset = 0.0;
        if (PresentationSource.FromVisual(this) is not null && PresentationSource.FromVisual(textBox) is not null)
        {
            verticalOffset = textBox.TranslatePoint(new Point(0, 0), this).Y;
        }

        var caretLine = textBox.GetLineIndexFromCharacterIndex(textBox.CaretIndex);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var normalTypeface = new Typeface(textBox.FontFamily, textBox.FontStyle, FontWeights.Normal, textBox.FontStretch);
        var activeTypeface = new Typeface(textBox.FontFamily, textBox.FontStyle, FontWeights.SemiBold, textBox.FontStretch);

        for (var line = startLine; line <= endLine; line++)
        {
            var charIndex = textBox.GetCharacterIndexFromLineIndex(line);
            if (charIndex < 0)
            {
                continue;
            }

            var rect = textBox.GetRectFromCharacterIndex(charIndex);
            if (rect.IsEmpty || double.IsInfinity(rect.Top) || double.IsInfinity(rect.Height))
            {
                continue;
            }

            var isCurrentLine = line == caretLine;
            var formatted = new FormattedText(
                (line + 1).ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                isCurrentLine ? activeTypeface : normalTypeface,
                textBox.FontSize,
                isCurrentLine ? ActiveTextBrush : NormalTextBrush,
                dpi);

            var x = width - RightPadding - formatted.Width;
            var y = rect.Top + verticalOffset + (rect.Height - formatted.Height) / 2.0;
            dc.DrawText(formatted, new Point(x, y));
        }
    }

    internal static int CountLines(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 1;
        }

        var lines = 1;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                lines++;
            }
        }

        return lines;
    }

    internal static int GetDigitCount(string? text)
    {
        var lines = CountLines(text);
        var digits = lines.ToString(CultureInfo.InvariantCulture).Length;
        return Math.Max(MinDigits, digits);
    }

    private static Brush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Pen CreateFrozenPen(byte r, byte g, byte b)
    {
        var pen = new Pen(CreateFrozenBrush(r, g, b), 1.0);
        pen.Freeze();
        return pen;
    }
}
