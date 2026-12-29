using CSharpCodeAnalyst.CodeGraph.Algorithms.Cycles;
using CSharpCodeAnalyst.CodeGraph.Contracts;

namespace CSharpCodeAnalyst.DsmMatrix.Model;

/// <summary>
///     Orders siblings so that dependencies end up below the diagonal: consumers on top, providers at the
///     bottom.
/// </summary>
/// <remarks>
///     The sibling graph is condensed to its strongly connected components, and the components are sorted
///     topologically. That yields the block triangular form directly in O(V + E): what remains above the
///     diagonal is always inside a cycle. Members of a cycle and siblings that do not depend on each other keep
///     their existing order, so the same project always sorts the same way. See
///     Documentation/Design/dsm-sorting.md.
/// </remarks>
public static class DsmPartitioner
{
    /// <param name="providers">For every sibling the indices of the siblings it uses.</param>
    /// <returns>The original indices from top to bottom.</returns>
    public static IReadOnlyList<int> Sort(IReadOnlyList<IReadOnlyCollection<int>> providers)
    {
        var components = Tarjan.FindStronglyConnectedComponents(new SiblingGraph(providers))
            .Select(scc => scc.Vertices.Order().ToList())
            .ToList();

        return SortComponents(components, providers);
    }

    /// <summary>
    ///     Kahn's algorithm: a component is placed once all of its consumers are. Among the components that are
    ///     ready, the one with the smallest original index comes first.
    /// </summary>
    private static List<int> SortComponents(List<List<int>> components, IReadOnlyList<IReadOnlyCollection<int>> providers)
    {
        var componentOf = new int[providers.Count];
        for (var component = 0; component < components.Count; component++)
        {
            foreach (var member in components[component])
            {
                componentOf[member] = component;
            }
        }

        var outgoing = components.Select(_ => new HashSet<int>()).ToList();
        var openConsumers = new int[components.Count];
        for (var consumer = 0; consumer < providers.Count; consumer++)
        {
            foreach (var provider in providers[consumer])
            {
                var from = componentOf[consumer];
                var to = componentOf[provider];
                if (from != to && outgoing[from].Add(to))
                {
                    openConsumers[to]++;
                }
            }
        }

        var ready = new PriorityQueue<int, int>();
        for (var component = 0; component < components.Count; component++)
        {
            if (openConsumers[component] == 0)
            {
                ready.Enqueue(component, components[component][0]);
            }
        }

        var order = new List<int>(providers.Count);
        while (ready.TryDequeue(out var component, out _))
        {
            order.AddRange(components[component]);
            foreach (var provider in outgoing[component])
            {
                if (--openConsumers[provider] == 0)
                {
                    ready.Enqueue(provider, components[provider][0]);
                }
            }
        }

        return order;
    }

    private sealed class SiblingGraph(IReadOnlyList<IReadOnlyCollection<int>> providers) : IGraphRepresentation<int>
    {
        public uint VertexCount
        {
            get => (uint)providers.Count;
        }

        public IReadOnlyCollection<int> GetNeighbors(int vertex)
        {
            return providers[vertex];
        }

        public bool IsVertex(int vertex)
        {
            return vertex >= 0 && vertex < providers.Count;
        }

        public bool IsEdge(int source, int target)
        {
            return providers[source].Contains(target);
        }

        public IReadOnlyCollection<int> GetVertices()
        {
            return Enumerable.Range(0, providers.Count).ToList();
        }
    }
}
