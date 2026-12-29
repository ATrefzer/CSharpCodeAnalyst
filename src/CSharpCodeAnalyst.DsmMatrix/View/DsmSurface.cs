using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using CSharpCodeAnalyst.DsmMatrix.Layout;

namespace CSharpCodeAnalyst.DsmMatrix.View;

/// <summary>
///     Base of the three areas that draw the matrix. A surface is only as large as what is visible of it, and
///     draws the section that the scroll offsets and the zoom select. Its <c>DataContext</c> is the
///     <see cref="DsmMatrixViewModel" />.
/// </summary>
/// <remarks>
///     Scaling happens while drawing and not with a layout transform. That keeps everything around the surfaces,
///     above all the scroll bars, at its normal size.
/// </remarks>
internal abstract class DsmSurface : FrameworkElement
{
    /// <summary>Scroll position in content units.</summary>
    public static readonly DependencyProperty HorizontalOffsetProperty = DependencyProperty.Register(
        nameof(HorizontalOffset), typeof(double), typeof(DsmSurface),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, OnOffsetChanged));

    /// <inheritdoc cref="HorizontalOffsetProperty" />
    public static readonly DependencyProperty VerticalOffsetProperty = DependencyProperty.Register(
        nameof(VerticalOffset), typeof(double), typeof(DsmSurface),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, OnOffsetChanged));

    /// <summary>Font size of both headers.</summary>
    protected const double HeaderFontSize = 14;

    /// <summary>
    ///     Below this size on screen the headers are drawn without text. It would only be noise, and thousands of
    ///     texts are what takes the most time in a matrix that is zoomed out.
    /// </summary>
    private const double MinHeaderFontSize = 4;

    /// <summary>Distance from the mouse to the tooltip below it.</summary>
    private const double ToolTipDistance = 20;

    private readonly double _fontSize;

    /// <summary>
    ///     A tooltip of our own instead of a new content for the property. WPF only positions a tooltip when it
    ///     opens, so it would stay where it is while the mouse moves on to other cells.
    /// </summary>
    private readonly ToolTip _toolTip;

    private DsmTextCache? _texts;

    /// <summary>Relative to the surface, on screen and not in content units.</summary>
    private Point _mousePosition;

    private object? _toolTipKey;

    protected DsmSurface(double fontSize)
    {
        _fontSize = fontSize;
        ClipToBounds = true;
        DataContextChanged += OnDataContextChanged;

        // Has to be set before the mouse enters the surface, WPF does not look for a tooltip later on.
        _toolTip = new ToolTip { Placement = PlacementMode.Relative, PlacementTarget = this };
        ToolTip = _toolTip;
        ToolTipOpening += (_, e) => e.Handled = !PrepareToolTip(Mouse.GetPosition(this));
    }

    public double HorizontalOffset
    {
        get => (double)GetValue(HorizontalOffsetProperty);
        set => SetValue(HorizontalOffsetProperty, value);
    }

    public double VerticalOffset
    {
        get => (double)GetValue(VerticalOffsetProperty);
        set => SetValue(VerticalOffsetProperty, value);
    }

    protected DsmMatrixViewModel? ViewModel { get; private set; }

    protected DsmTextCache Texts
    {
        get => _texts ??= new DsmTextCache(_fontSize, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    /// <summary>The visible width in content units.</summary>
    protected double VisibleWidth
    {
        get => ActualWidth / (ViewModel?.Zoom ?? 1.0);
    }

    /// <summary>The visible height in content units.</summary>
    protected double VisibleHeight
    {
        get => ActualHeight / (ViewModel?.Zoom ?? 1.0);
    }

    /// <summary>The area covered by rows and columns, in content units.</summary>
    protected abstract Size GetContentSize(DsmLayout layout);

    /// <summary>Draws in content units, scrolling and zoom are already applied.</summary>
    protected abstract void Render(DrawingContext dc, DsmMatrixViewModel viewModel);

    protected abstract void OnViewModelChanged(string? propertyName);

    /// <summary>Marks what is at this position, in content units, and provides the tooltip for it.</summary>
    protected abstract void HoverAt(DsmMatrixViewModel viewModel, Point position);

    protected sealed override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        UpdateHover();
    }

    protected sealed override void OnRender(DrawingContext dc)
    {
        if (ViewModel is null || ViewModel.Layout.Size == 0)
        {
            return;
        }

        var zoom = ViewModel.Zoom;
        dc.PushTransform(new MatrixTransform(zoom, 0, 0, zoom, -HorizontalOffset * zoom, -VerticalOffset * zoom));
        Render(dc, ViewModel);
        dc.Pop();
    }

    /// <summary>
    ///     Reacts to the mouse everywhere except in the empty space behind the last row and column. The default
    ///     would test everything that was drawn, on every mouse move.
    /// </summary>
    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters)
    {
        if (ViewModel is null || !new Rect(RenderSize).Contains(hitTestParameters.HitPoint))
        {
            return null;
        }

        var position = ToContent(hitTestParameters.HitPoint);
        var size = GetContentSize(ViewModel.Layout);
        return position.X < size.Width && position.Y < size.Height
            ? new PointHitTestResult(this, hitTestParameters.HitPoint)
            : null;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _texts = null;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        ViewModel?.Hover(null, null);

        // The mouse can come back to the same item, but at another position.
        _toolTipKey = null;
    }

    /// <summary>The mouse position in content units.</summary>
    protected Point GetContentPosition(MouseEventArgs e)
    {
        return ToContent(e.GetPosition(this));
    }

    /// <summary>
    ///     Shows another content next to the mouse if <paramref name="key" /> is not the item the tooltip was
    ///     created for.
    /// </summary>
    protected void UpdateToolTip(object key, Func<object> createContent)
    {
        if (!key.Equals(_toolTipKey))
        {
            _toolTipKey = key;
            _toolTip.Content = createContent();
            _toolTip.HorizontalOffset = _mousePosition.X;
            _toolTip.VerticalOffset = _mousePosition.Y + ToolTipDistance;
        }
    }

    protected static bool IsHeaderTextReadable(DsmMatrixViewModel viewModel)
    {
        return viewModel.Zoom * HeaderFontSize >= MinHeaderFontSize;
    }

    /// <summary>All digits have the same width, so the largest number is also the widest one.</summary>
    protected double GetOrderWidth(DsmLayout layout)
    {
        var largest = layout.Rows.Max(row => row.Element.Order);
        return Texts.Get(largest.ToString(CultureInfo.InvariantCulture)).Width;
    }

    protected static Rect GetCellRect(int column, int row)
    {
        return new Rect(DsmGeometry.CellStart(column), DsmGeometry.CellStart(row), DsmGeometry.CellSize, DsmGeometry.CellSize);
    }

    private static void OnOffsetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((DsmSurface)d).UpdateHover();
    }

    /// <summary>
    ///     Scrolling, zooming and expanding move something else below a mouse that stands still. The surface only
    ///     draws differently then, so WPF raises no mouse move, and without this call the crosshair and the
    ///     tooltip would stay with the previous cell.
    /// </summary>
    private void UpdateHover()
    {
        if (IsMouseOver)
        {
            MoveMouse(Mouse.GetPosition(this));
        }
    }

    /// <param name="position">Relative to the surface, on screen and not in content units.</param>
    internal void MoveMouse(Point position)
    {
        if (ViewModel is not null)
        {
            _mousePosition = position;
            HoverAt(ViewModel, ToContent(position));
        }
    }

    /// <summary>
    ///     When the mouse comes from another surface whose tooltip is open, WPF opens the next one at once, before
    ///     the first mouse move has arrived here. It does not try again if there is nothing to show at this point.
    /// </summary>
    /// <returns>False if there is nothing to show.</returns>
    internal bool PrepareToolTip(Point position)
    {
        MoveMouse(position);
        return _toolTipKey is not null;
    }

    private Point ToContent(Point position)
    {
        var zoom = ViewModel?.Zoom ?? 1.0;
        return new Point(position.X / zoom + HorizontalOffset, position.Y / zoom + VerticalOffset);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        // Weak events: the view model lives as long as the tab, but the tab control creates the view anew
        // whenever the tab is selected.
        if (ViewModel is not null)
        {
            PropertyChangedEventManager.RemoveHandler(ViewModel, OnViewModelPropertyChanged, string.Empty);
        }

        // The key holds an element, and with it the whole previous model.
        _toolTipKey = null;

        ViewModel = e.NewValue as DsmMatrixViewModel;
        if (ViewModel is not null)
        {
            PropertyChangedEventManager.AddHandler(ViewModel, OnViewModelPropertyChanged, string.Empty);
        }

        InvalidateMeasure();
        InvalidateVisual();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DsmMatrixViewModel.Layout))
        {
            // The same position can be another element now.
            _toolTipKey = null;
        }

        OnViewModelChanged(e.PropertyName);

        if (e.PropertyName is nameof(DsmMatrixViewModel.Layout) or nameof(DsmMatrixViewModel.Zoom))
        {
            UpdateHover();
        }
    }
}
