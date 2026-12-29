using CSharpCodeAnalyst.CodeGraph.Algorithms.Metrics;
using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.DsmMatrix.Model;

/// <summary>
///     Builds the matrix for a code graph. Safe to run on a worker thread.
/// </summary>
/// <remarks>
///     The dependencies come from <see cref="TypeGraph" />: one vertex per internal type, dependencies lifted to
///     the containing type and deduplicated, external types and self edges dropped. The hierarchy above the
///     types follows the parent chain of the code graph.
/// </remarks>
public sealed class CodeGraphDsmBuilder
{
    private readonly DsmModelBuilder _builder = new();
    private readonly CodeGraph.Graph.CodeGraph _codeGraph;
    private readonly Dictionary<string, DsmElement> _elements = [];
    private readonly HashSet<string> _passThroughNamespaces;

    private CodeGraphDsmBuilder(CodeGraph.Graph.CodeGraph codeGraph)
    {
        _codeGraph = codeGraph;
        _passThroughNamespaces = FindPassThroughNamespaces(codeGraph);
    }

    public static DsmModel Build(CodeGraph.Graph.CodeGraph codeGraph)
    {
        return new CodeGraphDsmBuilder(codeGraph).Build();
    }

    private DsmModel Build()
    {
        var typeGraph = TypeGraph.Build(_codeGraph);

        foreach (var typeId in typeGraph.Vertices)
        {
            AddWithAncestors(_codeGraph.Nodes[typeId]);
        }

        // TypeGraph deduplicates, so every edge has weight 1. Once it reports how many relationships an edge
        // stands for, that count belongs here.
        foreach (var (consumerId, providerIds) in typeGraph.Out)
        {
            foreach (var providerId in providerIds)
            {
                _builder.AddDependency(_elements[consumerId], _elements[providerId]);
            }
        }

        return _builder.Build();
    }

    /// <summary>
    ///     Namespaces that contain nothing but one other namespace. They are merged into that child, so
    ///     "A" -> "B" -> "C" -> types becomes one element "A.B.C".
    /// </summary>
    /// <remarks>
    ///     Kept as rows of their own they would cost a click that reveals nothing, a strip of width in the row
    ///     header, and one of only four depth colors.
    /// </remarks>
    private static HashSet<string> FindPassThroughNamespaces(CodeGraph.Graph.CodeGraph codeGraph)
    {
        return codeGraph.Nodes.Values
            .Where(element => element is { ElementType: CodeElementType.Namespace, IsExternal: false, Children.Count: 1 } &&
                              element.Children.First().ElementType is CodeElementType.Namespace)
            .Select(element => element.Id)
            .ToHashSet();
    }

    /// <summary>
    ///     Returns the matrix element for a code element and creates it, including all ancestors, if it is
    ///     missing.
    /// </summary>
    private DsmElement AddWithAncestors(CodeElement codeElement)
    {
        if (_elements.TryGetValue(codeElement.Id, out var existing))
        {
            return existing;
        }

        // The parent of a type is never a pass-through: it contains a type.
        var name = codeElement.Name;
        var ancestor = codeElement.Parent;
        while (ancestor is not null && _passThroughNamespaces.Contains(ancestor.Id))
        {
            name = $"{ancestor.Name}.{name}";
            ancestor = ancestor.Parent;
        }

        var parent = ancestor is null ? null : AddWithAncestors(ancestor);
        var element = _builder.AddElement(name, codeElement.ElementType.ToString(), parent, codeElement.Id, codeElement.IsGenerated);
        _elements[codeElement.Id] = element;
        return element;
    }
}
