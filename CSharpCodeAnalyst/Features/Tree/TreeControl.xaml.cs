using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using CSharpCodeAnalyst.Resources;
using CSharpCodeAnalyst.Shared.Messages;

namespace CSharpCodeAnalyst.Features.Tree;

public partial class TreeControl : UserControl
{
    public TreeControl()
    {
        InitializeComponent();
    }

    public void HandleLocateInTreeRequest(LocateInTreeRequest request)
    {
        if (DataContext is not TreeViewModel treeViewModel)
        {
            return;
        }

        var target = treeViewModel.ExpandParents(request.Id);
        if (target is null)
        {
            return;
        }

        Dispatcher.InvokeAsync(() =>
        {
            CodeTree.SelectedItems.Clear();
            CodeTree.SelectedItem = target;
            CodeTree.ScrollIntoView(target);
            CodeTree.UpdateLayout();
            if (CodeTree.ItemContainerGenerator.ContainerFromItem(target) is ListBoxItem container)
            {
                container.Focus();
            }
        }, DispatcherPriority.Render);
    }

    private void CodeTree_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is not TreeViewModel treeViewModel)
        {
            return;
        }

        var selected = CodeTree.SelectedItems.OfType<TreeItemViewModel>().ToList();
        treeViewModel.UpdateSelectedItems(selected);
    }

    private void TreeItem_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBoxItem listBoxItem)
        {
            return;
        }

        // Preserve an existing multi-selection when right-clicking one of the selected rows;
        // otherwise move selection to the clicked row (standard Explorer / VS behavior).
        if (!listBoxItem.IsSelected)
        {
            CodeTree.SelectedItems.Clear();
            listBoxItem.IsSelected = true;
        }

        listBoxItem.Focus();
        e.Handled = true;
    }

    private void TreeItem_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        // Ignore double-clicks on the expander toggle itself so it does not double-toggle.
        if (IsInsideToggleButton(e.OriginalSource as DependencyObject))
        {
            return;
        }

        if (sender is ListBoxItem { DataContext: TreeItemViewModel { HasVisibleChildren: true } item })
        {
            item.IsExpanded = !item.IsExpanded;
            e.Handled = true;
        }
    }

    private void CodeTree_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (CodeTree.SelectedItem is not TreeItemViewModel selected)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Right:
                if (selected.HasVisibleChildren)
                {
                    if (!selected.IsExpanded)
                    {
                        selected.IsExpanded = true;
                    }
                    else
                    {
                        var firstVisibleChild = FindFirstVisibleChild(selected);
                        if (firstVisibleChild != null)
                        {
                            SelectAndFocusItem(firstVisibleChild);
                        }
                    }

                    e.Handled = true;
                }

                break;

            case Key.Left:
                if (selected.HasVisibleChildren && selected.IsExpanded)
                {
                    selected.IsExpanded = false;
                    e.Handled = true;
                }
                else if (selected.Parent is { IsVisible: true } parent)
                {
                    SelectAndFocusItem(parent);
                    e.Handled = true;
                }

                break;

            case Key.Add:
            case Key.OemPlus:
                if (selected.HasVisibleChildren && !selected.IsExpanded)
                {
                    selected.IsExpanded = true;
                    e.Handled = true;
                }

                break;

            case Key.Subtract:
            case Key.OemMinus:
                if (selected.HasVisibleChildren && selected.IsExpanded)
                {
                    selected.IsExpanded = false;
                    e.Handled = true;
                }

                break;
        }
    }

    private void SelectAndFocusItem(TreeItemViewModel item)
    {
        CodeTree.SelectedItems.Clear();
        CodeTree.SelectedItem = item;
        CodeTree.ScrollIntoView(item);
        if (CodeTree.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem container)
        {
            container.Focus();
        }
    }

    private static TreeItemViewModel? FindFirstVisibleChild(TreeItemViewModel item)
    {
        var children = item.Children;
        for (var i = 0; i < children.Count; i++)
        {
            if (children[i].IsVisible)
            {
                return children[i];
            }
        }

        return null;
    }

    private static bool IsInsideToggleButton(DependencyObject? source)
    {
        var current = source;
        while (current != null)
        {
            if (current is ToggleButton)
            {
                return true;
            }

            if (current is ListBoxItem)
            {
                return false;
            }

            current = current is Visual or Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    private void TreeView_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not ListBox listBox)
        {
            return;
        }

        if (CodeTree.Items.Count == 0)
        {
            // Don't show context menu if tree is empty
            e.Handled = true;
            return;
        }

        // Check if we clicked on a row or empty space
        if ((e.OriginalSource as FrameworkElement)?.DataContext is not TreeItemViewModel treeItemViewModel)
        {
            // Clicked on empty space - show root-level context menu
            ShowRootContextMenu(listBox);
            e.Handled = true;
            return;
        }

        // Clicked on an item - use the normal context menu
        var selectedItems = listBox.SelectedItems.OfType<TreeItemViewModel>().ToList();
        var isMultiSelect = selectedItems.Count > 1;
        var canShowMenu = isMultiSelect
            ? selectedItems.Any(i => i.CanShowContextMenuForItem())
            : treeItemViewModel.CanShowContextMenuForItem();

        if (!canShowMenu)
        {
            e.Handled = true; // Cancel the context menu
            return;
        }

        // Update the refactoring movement parent
        if (listBox.DataContext is TreeViewModel tvm)
        {
            var parent = tvm.GetRefactoringNewMoveParent();
            if (isMultiSelect)
            {
                MenuRefactoringMove.Header = string.IsNullOrEmpty(parent)
                    ? Strings.Refactor_MoveSelectedCodeElements
                    : string.Format(Strings.Refactor_MoveSelectedCodeElementTo, parent);
            }
            else
            {
                MenuRefactoringMove.Header = string.IsNullOrEmpty(parent)
                    ? Strings.Refactor_MoveCodeElement
                    : string.Format(Strings.Refactor_MoveCodeElementTo, parent);
            }
        }
    }

    private static void ShowRootContextMenu(ListBox listBox)
    {
        if (listBox.DataContext is not TreeViewModel treeViewModel)
        {
            return;
        }

        var emptyContextMenu = new ContextMenu();
        var refactoringMenu = new MenuItem
        {
            Header = Strings.Refactor
        };

        var createMenuItem = new MenuItem
        {
            Header = Strings.Refactor_CreateCodeElement
        };

        // Command binding has issues with null parameters
        createMenuItem.Click += (_, _) =>
        {
            treeViewModel.RefactoringCreateCodeElementAtRoot();
        };

        emptyContextMenu.Items.Add(refactoringMenu);
        refactoringMenu.Items.Add(createMenuItem);

        emptyContextMenu.PlacementTarget = listBox;
        emptyContextMenu.IsOpen = true;
    }
}
