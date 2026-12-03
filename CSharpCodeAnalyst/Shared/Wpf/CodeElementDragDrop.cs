using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.Shared.Wpf;

/// <summary>
///     Implemented by row/tree item view models that can be dragged into the graph view.
/// </summary>
public interface ICodeElementProvider
{
    CodeElement? CodeElement { get; }
}

/// <summary>
///     Lightweight standard-WPF drag source and cross-boundary drop bridge for <see cref="CodeElement" />s.
///     Starts a native OLE drag containing the element's <see cref="CodeElement.FullName" /> as Unicode text
///     (so dropping into external editors like Notepad pastes the full name, while WebView2 receives a
///     standard HTML5 drop event and resolves the actual <see cref="CodeElement" /> via <see cref="TryConsumeDrop" />).
/// </summary>
public static class CodeElementDragDrop
{
    private static readonly TimeSpan DropGracePeriod = TimeSpan.FromSeconds(2);

    private static IReadOnlyList<CodeElement>? _pendingElements;
    private static string? _pendingText;
    private static DateTime _pendingExpiresAtUtc;

    public static readonly DependencyProperty IsDragSourceProperty =
        DependencyProperty.RegisterAttached(
            "IsDragSource",
            typeof(bool),
            typeof(CodeElementDragDrop),
            new PropertyMetadata(false, OnIsDragSourceChanged));

    private static readonly DependencyProperty DragCandidateProperty =
        DependencyProperty.RegisterAttached(
            "DragCandidate",
            typeof(DragCandidate),
            typeof(CodeElementDragDrop),
            new PropertyMetadata(null));

    /// <summary>
    ///     Raised on the UI thread before/after an OLE drag of code elements so the WebView2
    ///     only accepts drops originating from this app (ignoring text dragged from elsewhere).
    /// </summary>
    public static event Action<bool>? DragActiveChanged;

    public static bool GetIsDragSource(DependencyObject obj) => (bool)obj.GetValue(IsDragSourceProperty);

    public static void SetIsDragSource(DependencyObject obj, bool value) => obj.SetValue(IsDragSourceProperty, value);

    /// <summary>
    ///     Resolves and consumes the pending dragged elements when WebView2 reports a drop.
    ///     Returns false for expired sessions or foreign text drops.
    /// </summary>
    public static bool TryConsumeDrop(string? droppedText, out IReadOnlyList<CodeElement> elements)
    {
        if (_pendingElements is not null
            && DateTime.UtcNow <= _pendingExpiresAtUtc
            && NormalizeLineEndings(droppedText) == NormalizeLineEndings(_pendingText))
        {
            elements = _pendingElements;
            ClearPendingDrop();
            return true;
        }

        elements = [];
        return false;
    }

    private static void OnIsDragSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element)
        {
            return;
        }

        if ((bool)e.NewValue)
        {
            element.PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
            element.PreviewMouseMove += OnPreviewMouseMove;
            element.PreviewMouseLeftButtonUp += OnCancelCandidate;
            element.LostMouseCapture += OnCancelCandidate;
        }
        else
        {
            element.PreviewMouseLeftButtonDown -= OnPreviewMouseLeftButtonDown;
            element.PreviewMouseMove -= OnPreviewMouseMove;
            element.PreviewMouseLeftButtonUp -= OnCancelCandidate;
            element.LostMouseCapture -= OnCancelCandidate;
            element.ClearValue(DragCandidateProperty);
        }
    }

    private static void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not UIElement control)
        {
            return;
        }

        if (e.ClickCount != 1 || e.OriginalSource is not DependencyObject source)
        {
            control.ClearValue(DragCandidateProperty);
            return;
        }

        var element = FindDraggableCodeElement(source, control);
        if (element is null)
        {
            control.ClearValue(DragCandidateProperty);
            return;
        }

        control.SetValue(DragCandidateProperty, new DragCandidate(e.GetPosition(control), element));
    }

    private static void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not UIElement control)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            control.ClearValue(DragCandidateProperty);
            return;
        }

        if (control.GetValue(DragCandidateProperty) is not DragCandidate candidate)
        {
            return;
        }

        var delta = e.GetPosition(control) - candidate.StartPoint;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        control.ClearValue(DragCandidateProperty);
        StartDrag(control, [candidate.Element]);
    }

    private static void OnCancelCandidate(object sender, RoutedEventArgs e)
    {
        if (sender is UIElement control)
        {
            control.ClearValue(DragCandidateProperty);
        }
    }

    private static void StartDrag(DependencyObject dragSource, IReadOnlyList<CodeElement> elements)
    {
        if (elements.Count == 0)
        {
            return;
        }

        var text = string.Join(Environment.NewLine, elements.Select(el => el.FullName));
        _pendingElements = elements;
        _pendingText = text;
        _pendingExpiresAtUtc = DateTime.MaxValue;

        DragActiveChanged?.Invoke(true);
        var result = DragDropEffects.None;
        try
        {
            var data = new DataObject(DataFormats.UnicodeText, text);
            result = DragDrop.DoDragDrop(dragSource, data, DragDropEffects.Copy);
        }
        finally
        {
            DragActiveChanged?.Invoke(false);

            if (result == DragDropEffects.None)
            {
                ClearPendingDrop();
            }
            else
            {
                // WebView2 delivers WebMessageReceived asynchronously after DoDragDrop returns.
                // Keep the session briefly so the host message can consume it, while a drop into
                // an external app (e.g. Notepad) simply expires on its own.
                _pendingExpiresAtUtc = DateTime.UtcNow.Add(DropGracePeriod);
            }
        }
    }

    private static void ClearPendingDrop()
    {
        _pendingElements = null;
        _pendingText = null;
        _pendingExpiresAtUtc = DateTime.MinValue;
    }

    private static CodeElement? FindDraggableCodeElement(DependencyObject source, DependencyObject boundary)
    {
        var current = source;
        while (current is not null && !ReferenceEquals(current, boundary))
        {
            // Never hijack clicks on checkboxes, tree expanders, buttons, scrollbars, or column headers.
            if (current is ButtonBase or ScrollBar or Thumb or TextBoxBase or DataGridColumnHeader)
            {
                return null;
            }

            if (current is TreeViewItem or ListBoxItem or DataGridRow)
            {
                return (current as FrameworkElement)?.DataContext is ICodeElementProvider provider
                    ? provider.CodeElement
                    : null;
            }

            current = GetParent(current);
        }

        return null;
    }

    private static DependencyObject? GetParent(DependencyObject current)
    {
        return current is Visual or Visual3D
            ? VisualTreeHelper.GetParent(current)
            : LogicalTreeHelper.GetParent(current);
    }

    private static string? NormalizeLineEndings(string? value) => value?.Replace("\r\n", "\n");

    private sealed record DragCandidate(Point StartPoint, CodeElement Element);
}
