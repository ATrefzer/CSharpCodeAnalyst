using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.CodeGraph.Algorithms.FeatureMap;

/// <summary>
///     Stateful, UI-free exploration engine for the Feature Map. Owns all graph traversal (BFS
///     hop-wave, cycle detection, shortest-path parent pointers, subway edge classification, trace
///     column expansion, and bundled relationship lookup) so the web frontend stays a thin renderer.
///     <para>
///         Supports two graph projections:
///         <list type="bullet">
///             <item>Static compile-time dependencies (<see cref="FeatureMapQuery.ShowFlow" /> = false).</item>
///             <item>
///                 Runtime Flow (<see cref="FeatureMapQuery.ShowFlow" /> = true): inverts
///                 <see cref="RelationshipType.Implements" /> edges targeting interfaces in place
///                 (<c>Impl → Interface</c> becomes <c>Interface ⇢ Impl</c>, an "inverted flow" edge), mirroring
///                 Code Explorer's <c>Flow</c> mode without duplicating edges or creating false cycles.
///             </item>
///         </list>
///     </para>
/// </summary>
public sealed class FeatureMapEngine
{
    private readonly Dictionary<string, FeatureMapType> _typesById;
    private readonly DirectedAdjacency _staticGraph;
    private readonly DirectedAdjacency _flowGraph;

    internal FeatureMapEngine(
        FeatureMapModel model,
        Dictionary<(string Source, string Target), List<Relationship>> rawRelationships)
    {
        Model = model;
        _typesById = model.Types.ToDictionary(t => t.Id, StringComparer.Ordinal);
        _staticGraph = BuildAdjacency(rawRelationships, invertImplements: false);
        _flowGraph = BuildAdjacency(rawRelationships, invertImplements: true);
    }

    public FeatureMapModel Model { get; }

    /// <summary>
    ///     Computes the complete Hop-Wave spotlight, shortest-path tree, cycle set, folded utility
    ///     hits, and classified Subway edges for <paramref name="query" />.
    /// </summary>
    public FeatureMapSpotlight? ComputeSpotlight(FeatureMapQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (string.IsNullOrEmpty(query.StartTypeId) || !_typesById.ContainsKey(query.StartTypeId))
        {
            return null;
        }

        var graph = GraphFor(query.ShowFlow);
        var startId = query.StartTypeId;
        var outRes = RunBfs(graph, startId, FeatureMapDirection.Outgoing, query);
        var inRes = RunBfs(graph, startId, FeatureMapDirection.Incoming, query);

        // Mutual reachability within the active hop window indicates a genuine cycle through Start.
        var cycleIds = outRes.Distances.Keys
            .Where(id => id != startId && inRes.Distances.ContainsKey(id))
            .ToList();

        var active = query.Direction == FeatureMapDirection.Incoming ? inRes : outRes;

        var touchedAssemblies = active.Distances.Keys
            .Select(id => _typesById[id].AssemblyId)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var utilityHits = active.FoldedUtilities
            .Select(id =>
            {
                var t = _typesById[id];
                return new FeatureMapUtilityHit(t.Id, t.Name, t.FullName, t.ElementType, t.FanIn);
            })
            .OrderByDescending(u => u.FanIn)
            .ThenBy(u => u.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new FeatureMapSpotlight
        {
            StartTypeId = startId,
            Direction = query.Direction,
            PrimaryDistances = active.Distances,
            CycleTypeIds = cycleIds,
            TouchedAssemblyIds = touchedAssemblies,
            ParentSteps = active.ParentSteps,
            FoldedUtilityHits = utilityHits,
            SubwayEdges = BuildSubwayEdges(graph, active.Distances, query.Direction)
        };
    }

    /// <summary>
    ///     Computes the grouped neighbor list for the next Expanding Trace Column given the selected
    ///     types in the previous column. Every item keeps one <see cref="FeatureMapTraceLink" /> per
    ///     selected source type that reaches it.
    /// </summary>
    public FeatureMapTraceNeighbors GetTraceNeighbors(
        IReadOnlyList<string> sourceIds,
        FeatureMapQuery query,
        IReadOnlySet<string>? seenEarlierIds = null)
    {
        ArgumentNullException.ThrowIfNull(sourceIds);
        ArgumentNullException.ThrowIfNull(query);

        var graph = GraphFor(query.ShowFlow);
        var adj = query.Direction == FeatureMapDirection.Incoming ? graph.In : graph.Out;

        var invertedFlow = new Dictionary<string, TraceAccumulator>(StringComparer.Ordinal);
        var normal = new Dictionary<string, TraceAccumulator>(StringComparer.Ordinal);
        var utilities = new Dictionary<string, TraceAccumulator>(StringComparer.Ordinal);

        foreach (var srcId in sourceIds.Distinct(StringComparer.Ordinal))
        {
            if (!adj.TryGetValue(srcId, out var edges))
            {
                continue;
            }

            foreach (var edge in edges)
            {
                if (IsMuted(edge.TargetId, query))
                {
                    continue;
                }

                var targetBucket = IsFoldedUtility(edge.TargetId, query)
                    ? utilities
                    : edge.IsInvertedFlow ? invertedFlow : normal;

                if (!targetBucket.TryGetValue(edge.TargetId, out var acc))
                {
                    acc = new TraceAccumulator(edge.IsInvertedFlow, seenEarlierIds?.Contains(edge.TargetId) ?? false);
                    targetBucket[edge.TargetId] = acc;
                }

                acc.Links.Add(new FeatureMapTraceLink(srcId, edge.KindNames, edge.Weight));
                acc.Kinds.UnionWith(edge.Kinds);
            }
        }

        return new FeatureMapTraceNeighbors
        {
            InvertedFlow = MaterializeTraceItems(invertedFlow),
            Normal = MaterializeTraceItems(normal),
            Utilities = MaterializeTraceItems(utilities)
        };
    }

    /// <summary>
    ///     Returns the underlying fine-grained <see cref="Relationship" />s represented by the edge
    ///     <paramref name="sourceTypeId" /> → <paramref name="targetTypeId" /> of the projection selected by
    ///     <paramref name="showFlow" />, so clicking an edge populates the Info Panel exactly like Code
    ///     Explorer. For an inverted-flow edge (Flow only) the source is the interface.
    /// </summary>
    public IReadOnlyList<Relationship> GetEdgeRelationships(
        string sourceTypeId,
        string targetTypeId,
        bool isInvertedFlow,
        bool showFlow)
    {
        return GraphFor(showFlow).Relationships.TryGetValue((sourceTypeId, targetTypeId, isInvertedFlow), out var rels)
            ? rels
            : [];
    }

    private DirectedAdjacency GraphFor(bool showFlow)
    {
        return showFlow ? _flowGraph : _staticGraph;
    }

    private DirectedAdjacency BuildAdjacency(
        Dictionary<(string Source, string Target), List<Relationship>> rawRelationships,
        bool invertImplements)
    {
        var outMap = _typesById.Keys.ToDictionary(id => id, _ => new List<NeighborEdge>(), StringComparer.Ordinal);
        var inMap = _typesById.Keys.ToDictionary(id => id, _ => new List<NeighborEdge>(), StringComparer.Ordinal);
        var grouped = new Dictionary<(string Source, string Target, bool IsInvertedFlow), List<Relationship>>();

        foreach (var ((srcTypeId, dstTypeId), rels) in rawRelationships)
        {
            var invertsSome = invertImplements &&
                              _typesById.TryGetValue(dstTypeId, out var dstType) &&
                              dstType.ElementType == nameof(CodeElementType.Interface) &&
                              rels.Any(r => r.Type == RelationshipType.Implements);

            if (!invertsSome)
            {
                // Share the list instance: the static projection is exactly the raw grouping.
                grouped[(srcTypeId, dstTypeId, false)] = rels;
                continue;
            }

            var inverted = rels.Where(r => r.Type == RelationshipType.Implements).ToList();
            var rest = rels.Where(r => r.Type != RelationshipType.Implements).ToList();
            grouped[(dstTypeId, srcTypeId, true)] = inverted;
            if (rest.Count > 0)
            {
                grouped[(srcTypeId, dstTypeId, false)] = rest;
            }
        }

        foreach (var ((src, dst, isInvertedFlow), rels) in grouped
                     .OrderBy(kv => kv.Key.Source, StringComparer.Ordinal)
                     .ThenBy(kv => kv.Key.Target, StringComparer.Ordinal)
                     .ThenBy(kv => kv.Key.IsInvertedFlow))
        {
            var kinds = rels
                .Select(r => r.Type)
                .Distinct()
                .OrderBy(FeatureMapModelBuilder.GetRelationshipPriority)
                .ThenBy(k => k.ToString(), StringComparer.Ordinal)
                .ToList();
            var edge = new NeighborEdge(dst, rels.Count, kinds, kinds.Select(k => k.ToString()).ToList(), isInvertedFlow);

            outMap[src].Add(edge);
            inMap[dst].Add(edge with { TargetId = src });
        }

        return new DirectedAdjacency(outMap, inMap, grouped);
    }

    private BfsResult RunBfs(
        DirectedAdjacency graph,
        string startId,
        FeatureMapDirection dir,
        FeatureMapQuery query)
    {
        var adj = dir == FeatureMapDirection.Incoming ? graph.In : graph.Out;
        var distances = new Dictionary<string, int>(StringComparer.Ordinal) { [startId] = 0 };
        var parentSteps = new Dictionary<string, FeatureMapPathStep>(StringComparer.Ordinal);
        var foldedUtilities = new HashSet<string>(StringComparer.Ordinal);
        var limit = query.UnlimitedHops ? int.MaxValue : Math.Max(1, query.MaxHops);

        var queue = new Queue<string>();
        queue.Enqueue(startId);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var d = distances[current];
            if (d >= limit)
            {
                continue;
            }

            foreach (var edge in adj[current])
            {
                var next = edge.TargetId;
                if (IsMuted(next, query))
                {
                    continue;
                }

                if (IsFoldedUtility(next, query))
                {
                    foldedUtilities.Add(next);
                    continue;
                }

                if (!distances.TryAdd(next, d + 1))
                {
                    continue;
                }

                parentSteps[next] = new FeatureMapPathStep(
                    FromId: current,
                    ToId: next,
                    IsInvertedFlow: edge.IsInvertedFlow,
                    Kinds: edge.KindNames,
                    Weight: edge.Weight,
                    Direction: dir);
                queue.Enqueue(next);
            }
        }

        return new BfsResult(distances, parentSteps, foldedUtilities);
    }

    /// <summary>
    ///     Builds the Subway edges between reached stations, classified by
    ///     <see cref="FeatureMapEdgeCategory" />. <see cref="DirectedAdjacency.Out" /> holds at most one
    ///     edge per (source, target, inverted-flow) triple, so the result needs no further deduplication.
    /// </summary>
    private static List<FeatureMapSubwayEdge> BuildSubwayEdges(
        DirectedAdjacency graph,
        IReadOnlyDictionary<string, int> distances,
        FeatureMapDirection mode)
    {
        var edges = new List<FeatureMapSubwayEdge>();
        var incoming = mode == FeatureMapDirection.Incoming;

        foreach (var (depSourceId, depSourceHop) in distances)
        {
            foreach (var edge in graph.Out[depSourceId])
            {
                var depTargetId = edge.TargetId;
                if (!distances.TryGetValue(depTargetId, out var depTargetHop))
                {
                    continue;
                }

                // In Incoming mode the walk runs against the dependency direction: the station closer
                // to Start is the dependency target, and the arrow points back at it.
                var (fromId, toId, fromHop, toHop) = incoming
                    ? (depTargetId, depSourceId, depTargetHop, depSourceHop)
                    : (depSourceId, depTargetId, depSourceHop, depTargetHop);

                var category = toHop > fromHop
                    ? FeatureMapEdgeCategory.Forward
                    : toHop == fromHop ? FeatureMapEdgeCategory.SameHop : FeatureMapEdgeCategory.Backward;

                edges.Add(new FeatureMapSubwayEdge(
                    FromId: fromId,
                    ToId: toId,
                    DependencySourceId: depSourceId,
                    DependencyTargetId: depTargetId,
                    IsInvertedFlow: edge.IsInvertedFlow,
                    Kinds: edge.KindNames,
                    Weight: edge.Weight,
                    Category: category,
                    ArrowPointsToFrom: incoming));
            }
        }

        return edges;
    }

    private bool IsFoldedUtility(string typeId, FeatureMapQuery query)
    {
        if (!query.FoldUtilities || typeId == query.StartTypeId)
        {
            return false;
        }

        return _typesById.TryGetValue(typeId, out var t) && t.IsUtility;
    }

    private static bool IsMuted(string typeId, FeatureMapQuery query)
    {
        return typeId != query.StartTypeId && (query.MutedTypeIds?.Contains(typeId) ?? false);
    }

    private static List<FeatureMapTraceItem> MaterializeTraceItems(Dictionary<string, TraceAccumulator> bucket)
    {
        return bucket
            .Select(kv => new FeatureMapTraceItem(
                TypeId: kv.Key,
                Links: kv.Value.Links.OrderBy(l => l.FromId, StringComparer.Ordinal).ToList(),
                Kinds: kv.Value.Kinds
                    .OrderBy(FeatureMapModelBuilder.GetRelationshipPriority)
                    .ThenBy(k => k.ToString(), StringComparer.Ordinal)
                    .Select(k => k.ToString())
                    .ToList(),
                Weight: kv.Value.Links.Sum(l => l.Weight),
                IsInvertedFlow: kv.Value.IsInvertedFlow,
                IsCycle: kv.Value.IsCycle))
            .OrderByDescending(i => i.Weight)
            .ThenBy(i => i.TypeId, StringComparer.Ordinal)
            .ToList();
    }

    /// <param name="Kinds">Distinct relationship kinds, most informative first.</param>
    /// <param name="KindNames"><paramref name="Kinds" /> as display strings, computed once for the DTOs.</param>
    /// <param name="IsInvertedFlow">Inverted <see cref="RelationshipType.Implements" /> edge (Flow projection only).</param>
    private sealed record NeighborEdge(
        string TargetId,
        int Weight,
        IReadOnlyList<RelationshipType> Kinds,
        IReadOnlyList<string> KindNames,
        bool IsInvertedFlow);

    private sealed record DirectedAdjacency(
        Dictionary<string, List<NeighborEdge>> Out,
        Dictionary<string, List<NeighborEdge>> In,
        Dictionary<(string Source, string Target, bool IsInvertedFlow), List<Relationship>> Relationships);

    private sealed record BfsResult(
        Dictionary<string, int> Distances,
        Dictionary<string, FeatureMapPathStep> ParentSteps,
        HashSet<string> FoldedUtilities);

    private sealed class TraceAccumulator(bool isInvertedFlow, bool isCycle)
    {
        public List<FeatureMapTraceLink> Links { get; } = [];
        public HashSet<RelationshipType> Kinds { get; } = [];
        public bool IsInvertedFlow { get; } = isInvertedFlow;
        public bool IsCycle { get; } = isCycle;
    }
}
