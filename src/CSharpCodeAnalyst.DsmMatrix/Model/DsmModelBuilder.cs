namespace CSharpCodeAnalyst.DsmMatrix.Model;

/// <summary>
///     Collects elements and dependencies and turns them into a sorted <see cref="DsmModel" />. Shared by all
///     sources a matrix can come from.
/// </summary>
public sealed class DsmModelBuilder
{
    private readonly Dictionary<DsmElement, Dictionary<DsmElement, int>> _weights = [];

    public DsmElement Root { get; } = new(string.Empty, string.Empty, null, null, false);

    /// <param name="parent">Null adds the element directly below the root.</param>
    public DsmElement AddElement(string name, string typeName, DsmElement? parent = null, string? codeElementId = null, bool isGenerated = false)
    {
        return new DsmElement(name, typeName, parent ?? Root, codeElementId, isGenerated);
    }

    /// <summary>
    ///     Adds a dependency and counts it for all containers around the two elements as well, so that a
    ///     collapsed row shows the sum of what is inside.
    /// </summary>
    /// <remarks>
    ///     Only the ancestors below the closest common one take part. Above that point the dependency is
    ///     internal and crosses no boundary. This also means that a dependency between an element and its own
    ///     container counts nowhere.
    /// </remarks>
    public void AddDependency(DsmElement consumer, DsmElement provider, int weight = 1)
    {
        if (weight <= 0)
        {
            return;
        }

        var common = FindCommonAncestor(consumer, provider);

        for (var from = consumer; from != common; from = from.Parent!)
        {
            for (var to = provider; to != common; to = to.Parent!)
            {
                if (!_weights.TryGetValue(from, out var providers))
                {
                    providers = [];
                    _weights[from] = providers;
                }

                providers[to] = providers.GetValueOrDefault(to) + weight;
            }
        }
    }

    public DsmModel Build()
    {
        SortChildren(Root);

        var order = 0;
        AssignOrder(Root, ref order);

        return new DsmModel(Root, _weights);
    }

    private static DsmElement FindCommonAncestor(DsmElement first, DsmElement second)
    {
        while (first != second)
        {
            if (first.Level >= second.Level)
            {
                first = first.Parent!;
            }
            else
            {
                second = second.Parent!;
            }
        }

        return first;
    }

    /// <summary>Children only ever move among their siblings, so the hierarchy stays as it is.</summary>
    private void SortChildren(DsmElement element)
    {
        var children = element.Children;
        if (children.Count > 1)
        {
            var indices = new Dictionary<DsmElement, int>(children.Count);
            for (var i = 0; i < children.Count; i++)
            {
                indices[children[i]] = i;
            }

            var providers = children.Select(child => FindSiblingProviders(child, indices)).ToList();
            element.ReorderChildren(DsmPartitioner.Sort(providers));
        }

        foreach (var child in element.Children)
        {
            SortChildren(child);
        }
    }

    private List<int> FindSiblingProviders(DsmElement child, Dictionary<DsmElement, int> siblings)
    {
        var result = new List<int>();
        if (_weights.TryGetValue(child, out var providers))
        {
            foreach (var provider in providers.Keys)
            {
                if (siblings.TryGetValue(provider, out var index))
                {
                    result.Add(index);
                }
            }
        }

        return result;
    }

    private static void AssignOrder(DsmElement element, ref int order)
    {
        element.Order = order++;
        foreach (var child in element.Children)
        {
            AssignOrder(child, ref order);
        }
    }
}
