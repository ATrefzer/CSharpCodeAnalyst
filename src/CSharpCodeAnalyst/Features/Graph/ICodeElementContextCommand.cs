using System.Windows.Media;
using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.Features.Graph;

public interface ICodeElementContextCommand
{
    bool IsVisible { get; set; }
    string Label { get; }
    ImageSource? Icon { get; }

    /// <summary>
    ///     Optional keyboard shortcut hint rendered on the right side of the menu item
    ///     (e.g. "↓", "PgDn"). Informational only; the actual key binding lives in the view.
    /// </summary>
    string? InputGestureText => null;

    /// <summary>
    ///     Optional tooltip shown when hovering the menu item, e.g. to tell apart commands whose
    ///     labels sound alike.
    /// </summary>
    string? ToolTip => null;

    bool IsDoubleClickable { get; set; }
    bool CanHandle(CodeElement item);

    /// <summary>
    ///     Whether the (visible) command is enabled for this element. Lets a command always
    ///     appear in the menu but render grayed-out when it does not apply (default: enabled).
    /// </summary>
    bool CanExecute(CodeElement item) => true;

    void Invoke(CodeElement item);
}