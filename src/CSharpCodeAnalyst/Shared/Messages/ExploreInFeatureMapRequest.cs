using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.Shared.Messages;

/// <summary>
///     Asks the main window to open (or focus) the Feature Map tab with the spotlight aimed at
///     <see cref="Element" /> (or its containing type if a member was chosen).
/// </summary>
public sealed class ExploreInFeatureMapRequest(CodeElement element)
{
    public CodeElement Element { get; } = element;
}
