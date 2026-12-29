using CSharpCodeAnalyst.CodeGraph.Algorithms.Cycles;
using CSharpCodeAnalyst.CodeGraph.Contracts;

namespace CodeParserTests.UnitTests.Cycles;

[TestFixture]
public class TarjanTests
{
    [Test]
    public void FindStronglyConnectedComponents_SimpleCircularDependency_ReturnsSingleSCC()
    {
        var nodeA = new SearchNode("A", null!);
        var nodeB = new SearchNode("B", null!);
        var nodeC = new SearchNode("C", null!);

        nodeA.Dependencies.Add(nodeB);
        nodeB.Dependencies.Add(nodeC);
        nodeC.Dependencies.Add(nodeA);

        var graph = new List<SearchNode> { nodeA, nodeB, nodeC };

        var sccs = Tarjan.FindStronglyConnectedComponents(new SearchGraph(graph));

        Assert.That(sccs.Count, Is.EqualTo(1));
        Assert.That(sccs[0].Vertices.Count, Is.EqualTo(3));
        Assert.That(sccs[0].Vertices.Contains(nodeA));
        Assert.That(sccs[0].Vertices.Contains(nodeB));
        Assert.That(sccs[0].Vertices.Contains(nodeC));
    }

    [Test]
    public void FindStronglyConnectedComponents_RandomGraphs_GroupsExactlyTheMutuallyReachableVertices()
    {
        var random = new Random(1);
        for (var run = 0; run < 200; run++)
        {
            var size = random.Next(1, 15);
            var neighbors = Enumerable.Range(0, size)
                .Select(_ => Enumerable.Range(0, random.Next(4)).Select(_ => random.Next(size)).Distinct().ToList())
                .ToList();
            var reachable = Enumerable.Range(0, size).Select(vertex => FindReachable(neighbors, vertex)).ToList();

            var sccs = Tarjan.FindStronglyConnectedComponents(new IndexGraph(neighbors));

            Assert.That(sccs.SelectMany(scc => scc.Vertices), Is.EquivalentTo(Enumerable.Range(0, size)));
            foreach (var scc in sccs)
            {
                var first = scc.Vertices.First();
                var expected = Enumerable.Range(0, size).Where(v => reachable[first].Contains(v) && reachable[v].Contains(first));
                Assert.That(scc.Vertices, Is.EquivalentTo(expected));
            }
        }
    }

    /// <summary>With a recursive search this ends the whole process, a stack overflow cannot be caught.</summary>
    [Test]
    public void FindStronglyConnectedComponents_VeryLongPath_DoesNotOverflowTheStack()
    {
        const int size = 200_000;
        var chain = Enumerable.Range(0, size).Select(i => new List<int>(i == size - 1 ? [] : [i + 1])).ToList();
        var circle = Enumerable.Range(0, size).Select(i => new List<int> { (i + 1) % size }).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(Tarjan.FindStronglyConnectedComponents(new IndexGraph(chain)), Has.Count.EqualTo(size));
            Assert.That(Tarjan.FindStronglyConnectedComponents(new IndexGraph(circle)).Single().Vertices, Has.Count.EqualTo(size));
        });
    }

    private static HashSet<int> FindReachable(List<List<int>> neighbors, int start)
    {
        var found = new HashSet<int> { start };
        var open = new Queue<int>([start]);
        while (open.TryDequeue(out var vertex))
        {
            foreach (var neighbor in neighbors[vertex].Where(found.Add))
            {
                open.Enqueue(neighbor);
            }
        }

        return found;
    }

    private sealed class IndexGraph(List<List<int>> neighbors) : IGraphRepresentation<int>
    {
        public uint VertexCount
        {
            get => (uint)neighbors.Count;
        }

        public IReadOnlyCollection<int> GetNeighbors(int vertex)
        {
            return neighbors[vertex];
        }

        public bool IsVertex(int vertex)
        {
            return vertex >= 0 && vertex < neighbors.Count;
        }

        public bool IsEdge(int source, int target)
        {
            return neighbors[source].Contains(target);
        }

        public IReadOnlyCollection<int> GetVertices()
        {
            return Enumerable.Range(0, neighbors.Count).ToList();
        }
    }
}