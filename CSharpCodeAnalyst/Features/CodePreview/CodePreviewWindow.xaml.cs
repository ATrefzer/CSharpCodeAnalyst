using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CSharpCodeAnalyst.Features.CodePreview;

public partial class CodePreviewWindow : Window
{
    private const int ContextLinesAboveTarget = 6;

    private readonly CodePreviewViewModel _viewModel;
    private bool _hasBeenPositioned;
    private bool _suppressDeactivate;

    public CodePreviewWindow(CodePreviewViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        _viewModel.ScrollToLineRequested += OnScrollToLineRequested;
        _viewModel.CloseRequested += Hide;
    }

    internal bool AllowClose { get; set; }

    public void ShowAndFocus()
    {
        if (!_hasBeenPositioned)
        {
            PositionOverOwner();
            _hasBeenPositioned = true;
        }

        _suppressDeactivate = true;
        try
        {
            if (!IsVisible)
            {
                Show();
            }

            Activate();
            if (_viewModel.TargetLineIndex >= 0)
            {
                OnScrollToLineRequested(_viewModel.TargetLineIndex);
            }
        }
        finally
        {
            // Release deactivation guard after the activation message cycle settles so opening
            // from a context menu does not immediately trigger auto-hide.
            Dispatcher.InvokeAsync(() => _suppressDeactivate = false, DispatcherPriority.Input);
        }
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);

        if (_suppressDeactivate || _viewModel.IsPinned || !IsVisible)
        {
            return;
        }

        // Defer hiding until after the activating click on the owner window has been routed:
        // if the user clicked another preview button (ClickMode="Press"), ShowAndFocus() runs
        // first and re-activates this window, so the deferred check keeps it open at the new
        // location instead of swallowing the click and closing.
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsActive && !_suppressDeactivate && !_viewModel.IsPinned && IsVisible)
            {
                Hide();
            }
        }, DispatcherPriority.Background);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        _viewModel.ScrollToLineRequested -= OnScrollToLineRequested;
        _viewModel.CloseRequested -= Hide;
        base.OnClosing(e);
    }

    private void PositionOverOwner()
    {
        var workArea = SystemParameters.WorkArea;
        if (Owner is { IsVisible: true } owner)
        {
            var ownerLeft = owner.WindowState == WindowState.Maximized ? workArea.Left : owner.Left;
            var ownerTop = owner.WindowState == WindowState.Maximized ? workArea.Top : owner.Top;
            var ownerWidth = owner.ActualWidth > 0 ? owner.ActualWidth : workArea.Width;
            var ownerHeight = owner.ActualHeight > 0 ? owner.ActualHeight : workArea.Height;

            // Place cleanly over the right-hand working area, leaving the left panel visible.
            Left = Math.Clamp(ownerLeft + ownerWidth - Width - 36, workArea.Left + 16, Math.Max(workArea.Left + 16, workArea.Right - Width - 16));
            Top = Math.Clamp(ownerTop + (ownerHeight - Height) / 2, workArea.Top + 16, Math.Max(workArea.Top + 16, workArea.Bottom - Height - 16));
        }
        else
        {
            Left = workArea.Left + (workArea.Width - Width) / 2;
            Top = workArea.Top + (workArea.Height - Height) / 2;
        }
    }

    private void OnScrollToLineRequested(int targetLineIndex)
    {
        if (targetLineIndex < 0)
        {
            return;
        }

        Dispatcher.InvokeAsync(() =>
        {
            if (targetLineIndex >= CodeList.Items.Count)
            {
                return;
            }

            CodeList.UpdateLayout();
            var scrollViewer = FindVisualChild<ScrollViewer>(CodeList);
            if (scrollViewer != null)
            {
                // ScrollUnit="Item": vertical offset equals the top visible line index.
                var topLine = Math.Max(0, targetLineIndex - ContextLinesAboveTarget);
                scrollViewer.ScrollToVerticalOffset(topLine);
                scrollViewer.ScrollToHorizontalOffset(0);
            }
            else
            {
                CodeList.ScrollIntoView(CodeList.Items[targetLineIndex]);
            }
        }, DispatcherPriority.Loaded);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.ClickCount == 1 && e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void CodeList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.C && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            var selectedLines = CodeList.SelectedItems
                .OfType<SourceCodeLine>()
                .OrderBy(l => l.LineNumber)
                .Select(l => l.Text)
                .ToList();

            if (selectedLines.Count > 0)
            {
                Clipboard.SetText(string.Join(Environment.NewLine, selectedLines));
                e.Handled = true;
            }
        }
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T typed)
            {
                return typed;
            }

            var descendant = FindVisualChild<T>(child);
            if (descendant != null)
            {
                return descendant;
            }
        }

        return null;
    }
}
