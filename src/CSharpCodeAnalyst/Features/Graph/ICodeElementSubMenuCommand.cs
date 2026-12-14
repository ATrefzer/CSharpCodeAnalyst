using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.Features.Graph;

/// <summary>
///     A context-menu entry that opens a sub-menu whose child commands can be built dynamically
///     for the right-clicked <see cref="CodeElement" />.
/// </summary>
public interface ICodeElementSubMenuCommand : ICodeElementContextCommand
{
    IReadOnlyList<ICodeElementContextCommand> GetChildren(CodeElement item);
}
