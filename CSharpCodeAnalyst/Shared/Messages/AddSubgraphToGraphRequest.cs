using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.Shared.Messages;

/// <summary>
///     Adds the given elements to the Code Explorer graph together with all connecting
///     relationships between them (including relationships between their descendants), so a
///     discovered path arrives with visible rolled-up edges instead of isolated nodes.
/// </summary>
public sealed class AddSubgraphToGraphRequest(IEnumerable<CodeElement> nodes, bool addCollapsed = true)
{
    public IReadOnlyList<CodeElement> Nodes { get; } = nodes.ToList();

    public bool AddCollapsed { get; } = addCollapsed;
}
