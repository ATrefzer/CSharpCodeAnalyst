using System.Windows.Controls;
using System.Windows.Media;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Features.Graph;

namespace CSharpCodeAnalyst.Features.WebGraph;

/// <summary>
///     Builds WPF context menus shown on top of the web view, based on the registered commands
///     and the current context (right-clicked element(s) and selection).
/// </summary>
internal static class WebContextMenuFactory
{
    /// <summary>Node menu: commands for the right-clicked element, with sub-menus and separators.</summary>
    public static ContextMenu BuildForNode(IReadOnlyList<ICodeElementContextCommand> commands, CodeElement element)
    {
        var menu = new ContextMenu();
        PopulateNodeItems(menu.Items, commands, element);
        return menu;
    }

    private static void PopulateNodeItems(ItemCollection items, IReadOnlyList<ICodeElementContextCommand> commands,
        CodeElement element)
    {
        var pendingSeparator = false;

        foreach (var cmd in commands)
        {
            if (cmd is SeparatorCommand)
            {
                if (items.Count > 0)
                {
                    pendingSeparator = true;
                }

                continue;
            }

            if (!cmd.IsVisible || !cmd.CanHandle(element))
            {
                continue;
            }

            if (cmd is ICodeElementSubMenuCommand subMenuCommand)
            {
                var subMenu = new MenuItem
                {
                    Header = subMenuCommand.Label,
                    Icon = CreateIcon(subMenuCommand.Icon),
                    IsEnabled = subMenuCommand.CanExecute(element)
                };
                PopulateNodeItems(subMenu.Items, subMenuCommand.GetChildren(element), element);
                if (subMenu.Items.Count == 0)
                {
                    continue;
                }

                if (pendingSeparator)
                {
                    items.Add(new Separator());
                    pendingSeparator = false;
                }

                items.Add(subMenu);
                continue;
            }

            if (pendingSeparator)
            {
                items.Add(new Separator());
                pendingSeparator = false;
            }

            var menuItem = new MenuItem
            {
                Header = cmd.Label,
                Icon = CreateIcon(cmd.Icon),
                IsEnabled = cmd.CanExecute(element)
            };
            if (!string.IsNullOrEmpty(cmd.InputGestureText))
            {
                menuItem.InputGestureText = cmd.InputGestureText;
            }

            if (!string.IsNullOrEmpty(cmd.ToolTip))
            {
                menuItem.ToolTip = cmd.ToolTip;
            }

            menuItem.Click += (_, _) => cmd.Invoke(element);
            items.Add(menuItem);
        }
    }

    /// <summary>Edge menu: commands for the bundled relationships, with sub-menu groups.</summary>
    public static ContextMenu BuildForEdge(IReadOnlyList<IRelationshipContextCommand> commands,
        string sourceId, string targetId, List<Relationship> relationships)
    {
        var menu = new ContextMenu();
        if (relationships.Count == 0)
        {
            return menu;
        }

        var subMenus = new Dictionary<string, MenuItem>();
        foreach (var cmd in commands)
        {
            if (!cmd.CanHandle(relationships))
            {
                continue;
            }

            var menuItem = new MenuItem
            {
                Header = cmd.Label,
                Icon = CreateIcon(cmd.Icon),
                IsEnabled = cmd.CanExecute(relationships)
            };
            menuItem.Click += (_, _) => cmd.Invoke(sourceId, targetId, relationships);

            if (!string.IsNullOrEmpty(cmd.SubMenuGroup))
            {
                if (!subMenus.TryGetValue(cmd.SubMenuGroup, out var parentMenu))
                {
                    parentMenu = new MenuItem { Header = cmd.SubMenuGroup };
                    subMenus[cmd.SubMenuGroup] = parentMenu;
                    menu.Items.Add(parentMenu);
                }

                parentMenu.Items.Add(menuItem);
            }
            else
            {
                menu.Items.Add(menuItem);
            }
        }

        return menu;
    }

    /// <summary>Background menu: global commands operating on the current selection.</summary>
    public static ContextMenu BuildForGlobal(IReadOnlyList<IGlobalCommand> commands, List<CodeElement> selectedElements)
    {
        var menu = new ContextMenu();
        foreach (var command in commands)
        {
            if (!command.CanHandle(selectedElements))
            {
                continue;
            }

            var menuItem = new MenuItem { Header = command.Label, Icon = CreateIcon(command.Icon) };
            menuItem.Click += (_, _) => command.Invoke(selectedElements);
            menu.Items.Add(menuItem);
        }

        return menu;
    }

    private static Image? CreateIcon(ImageSource? source)
    {
        if (source is null)
        {
            return null;
        }

        return new Image { Width = 16, Height = 16, Source = source };
    }
}