using CSharpCodeAnalyst.CodeGraph.Contracts;

namespace CSharpCodeAnalyst.CodeGraph.Algorithms.Cycles;

/// <summary>
///     Returns the strongly connected components.
///     Cycles are restricted by these components.
/// </summary>
public class Scc<TVertex>
{
    public HashSet<TVertex> Vertices = [];
}

public static class Tarjan
{
    /// <summary>
    ///     O(|E| + |V|)
    /// </summary>
    public static List<Scc<TVertex>> FindStronglyConnectedComponents<TVertex>(IGraphRepresentation<TVertex> graph)
        where TVertex : notnull
    {
        var sccs = new List<Scc<TVertex>>();

        var idMap = new Dictionary<TVertex, int>();
        var lowMap = new Dictionary<TVertex, int>();
        var stack = new Stack<TVertex>();
        var inStack = new HashSet<TVertex>();

        foreach (var vertex in graph.GetVertices())
        {
            if (!idMap.ContainsKey(vertex))
            {
                Dfs(graph, vertex, idMap, lowMap, stack, inStack, sccs);
            }
        }

        return sccs;
    }

    /// <summary>
    ///     Keeps the path to the current vertex in a stack of its own instead of calling itself. The path can be
    ///     as long as the number of vertices, and some thousand nested calls overflow the stack of the thread,
    ///     which ends the process.
    /// </summary>
    private static void Dfs<TVertex>(IGraphRepresentation<TVertex> graph,
        TVertex start,
        Dictionary<TVertex, int> idMap,
        Dictionary<TVertex, int> lowMap,
        Stack<TVertex> stack,
        HashSet<TVertex> inStack, // visited
        List<Scc<TVertex>> sccs) where TVertex : notnull
    {
        // The vertices from start to the current one, each with the neighbors that are still to be visited.
        var path = new Stack<(TVertex Vertex, IEnumerator<TVertex> Neighbors)>();
        Enter(start);

        while (path.Count > 0)
        {
            var (u, neighbors) = path.Peek();
            if (neighbors.MoveNext())
            {
                var v = neighbors.Current;
                if (!idMap.ContainsKey(v))
                {
                    // Unvisited vertex
                    Enter(v);
                }
                else if (inStack.Contains(v))
                {
                    // Back edge, nothing to visit but update low link id.
                    lowMap[u] = Math.Min(lowMap[u], lowMap[v]);
                }

                // Otherwise a cross edge, the vertex already belongs to an SCC.
                continue;
            }

            // All neighbors are done.
            path.Pop();
            neighbors.Dispose();

            if (lowMap[u] == idMap[u])
            {
                // Vertex is root of SCC.
                sccs.Add(PopScc(u));
            }

            if (path.TryPeek(out var previous))
            {
                lowMap[previous.Vertex] = Math.Min(lowMap[previous.Vertex], lowMap[u]);
            }
        }

        return;

        void Enter(TVertex vertex)
        {
            // Next available Id
            idMap[vertex] = idMap.Count;
            lowMap[vertex] = idMap[vertex];
            stack.Push(vertex);
            inStack.Add(vertex);
            path.Push((vertex, graph.GetNeighbors(vertex).GetEnumerator()));
        }

        Scc<TVertex> PopScc(TVertex root)
        {
            var scc = new Scc<TVertex>();
            while (stack.TryPop(out var popped))
            {
                inStack.Remove(popped);
                scc.Vertices.Add(popped);
                if (popped.Equals(root))
                {
                    break;
                }
            }

            return scc;
        }
    }
}