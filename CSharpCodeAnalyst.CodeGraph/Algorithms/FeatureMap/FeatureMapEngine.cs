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
///                 (<c>Impl → Interface</c> becomes <c>Interface ⇢ Impl</c>), mirroring Code Explorer's
///                 <c>Flow</c> mode without duplicating edges or creating false cycles.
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
        _staticGraph = BuildAdjacency(model.Types, rawRelationships, invertImplements: false);
        _flowGraph = BuildAdjacency(model.Types, rawRelationships, invertImplements: true);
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

        var graph = query.ShowFlow ? _flowGraph : _staticGraph;
        var startId = query.StartTypeId;
        var outRes = RunBfs(graph, startId, FeatureMapDirection.Outgoing, query);
        var inRes = RunBfs(graph, startId, FeatureMapDirection.Incoming, query);

        // Mutual reachability within the active hop window indicates a genuine cycle through Start.
        var cycleIds = new List<string>();
        foreach (var id in outRes.Distances.Keys)
        {
            if (id != startId && inRes.Distances.ContainsKey(id))
            {
                cycleIds.Add(id);
            }
        }

        var active = query.Direction == FeatureMapDirection.Incoming ? inRes : outRes;

        var touchedAssemblies = active.Distances.Keys
            .Select(id => _typesById[id].AssemblyId)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var utilityHits = active.FoldedUtilities
            .Select(kv =>
            {
                var t = _typesById[kv.Key];
                return new FeatureMapUtilityHit(t.Id, t.Name, t.FullName, t.ElementType, t.FanIn, kv.Value.Count);
            })
            .OrderByDescending(u => u.FanIn)
            .ThenBy(u => u.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var subwayEdges = BuildSubwayEdges(graph, active.Distances, query.Direction);

        return new FeatureMapSpotlight
        {
            StartTypeId = startId,
            Direction = query.Direction.ToString().ToLowerInvariant(),
            PrimaryDistances = active.Distances,
            CycleTypeIds = cycleIds,
            TouchedAssemblyIds = touchedAssemblies,
            ParentSteps = active.ParentSteps,
            FoldedUtilityHits = utilityHits,
            SubwayEdges = subwayEdges
        };
    }

    /// <summary>
    ///     Computes the grouped neighbor list for the next Expanding Trace Column given the selected
    ///     types in the previous column.
    /// </summary>
    public FeatureMapTraceNeighbors GetTraceNeighbors(
        IReadOnlyList<string> sourceIds,
        FeatureMapQuery query,
        IReadOnlySet<string>? seenEarlierIds = null)
    {
        ArgumentNullException.ThrowIfNull(sourceIds);
        ArgumentNullException.ThrowIfNull(query);

        var graph = query.ShowFlow ? _flowGraph : _staticGraph;
        var adj = query.Direction == FeatureMapDirection.Incoming ? graph.In : graph.Out;

        var bridges = new Dictionary<string, TraceAccumulator>(StringComparer.Ordinal);
        var normal = new Dictionary<string, TraceAccumulator>(StringComparer.Ordinal);
        var utilities = new Dictionary<string, TraceAccumulator>(StringComparer.Ordinal);

        foreach (var srcId in sourceIds)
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

                var targetBucket = edge.IsInvertedFlow
                    ? bridges
                    : (IsFoldedUtility(edge.TargetId, query) ? utilities : normal);

                if (!targetBucket.TryGetValue(edge.TargetId, out var acc))
                {
                    acc = new TraceAccumulator(edge.IsInvertedFlow, seenEarlierIds?.Contains(edge.TargetId) ?? false);
                    targetBucket[edge.TargetId] = acc;
                }

                acc.FromIds.Add(srcId);
                acc.Weight += edge.Weight;
                foreach (var kind in edge.Kinds)
                {
                    acc.Kinds.Add(kind);
                }
            }
        }

        return new FeatureMapTraceNeighbors
        {
            Bridges = MaterializeTraceItems(bridges),
            Normal = MaterializeTraceItems(normal),
            Utilities = MaterializeTraceItems(utilities)
        };
    }

    /// <summary>
    ///     Returns the underlying fine-grained <see cref="Relationship" />s represented by an edge
    ///     between <paramref name="sourceTypeId" /> and <paramref name="targetTypeId" /> so clicking
    ///     an edge in Subway populates the Info Panel exactly like Code Explorer.
    /// </summary>
    public IReadOnlyList<Relationship> GetEdgeRelationships(
        string sourceTypeId,
        string targetTypeId,
        bool isBridge,
        bool showFlow = true)
    {
        var graph = showFlow ? _flowGraph : _staticGraph;
        if (graph.Relationships.TryGetValue((sourceTypeId, targetTypeId, isBridge), out var rels))
        {
            return rels;
        }

        // Fallback lookup in case caller did not match showFlow flag.
        var other = showFlow ? _staticGraph : _flowGraph;
        return other.Relationships.TryGetValue((sourceTypeId, targetTypeId, isBridge), out var fallback)
            ? fallback
            : [];
    }

    private DirectedAdjacency BuildAdjacency(
        IReadOnlyList<FeatureMapType> types,
        Dictionary<(string Source, string Target), List<Relationship>> rawRelationships,
        bool invertImplements)
    {
        var outMap = types.ToDictionary(t => t.Id, _ => new List<NeighborEdge>(), StringComparer.Ordinal);
        var inMap = types.ToDictionary(t => t.Id, _ => new List<NeighborEdge>(), StringComparer.Ordinal);
        var grouped = new Dictionary<(string Source, string Target, bool IsInverted), List<Relationship>>();

        foreach (var ((srcTypeId, dstTypeId), rels) in rawRelationships)
        {
            var dstIsInterface = _typesById.TryGetValue(dstTypeId, out var dstType) &&
                                 dstType.ElementType == nameof(CodeElementType.Interface);

            foreach (var rel in rels)
            {
                var shouldInvert = invertImplements &&
                                   rel.Type == RelationshipType.Implements &&
                                   dstIsInterface;

                var edgeSrc = shouldInvert ? dstTypeId : srcTypeId;
                var edgeDst = shouldInvert ? srcTypeId : dstTypeId;
                var key = (edgeSrc, edgeDst, shouldInvert);

                if (!grouped.TryGetValue(key, out var list))
                {
                    list = [];
                    grouped[key] = list;
                }

                list.Add(rel);
            }
        }

        foreach (var ((src, dst, isInverted), rels) in grouped
                     .OrderBy(kv => kv.Key.Source, StringComparer.Ordinal)
                     .ThenBy(kv => kv.Key.Target, StringComparer.Ordinal)
                     .ThenBy(kv => kv.Key.IsInverted))
        {
            if (src == dst || !outMap.ContainsKey(src) || !inMap.ContainsKey(dst))
            {
                continue;
            }

            var kinds = rels
                .Select(r => r.Type)
                .Distinct()
                .OrderBy(FeatureMapModelBuilder.GetRelationshipPriority)
                .ThenBy(k => k.ToString(), StringComparer.Ordinal)
                .Select(k => k.ToString())
                .ToList();

            outMap[src].Add(new NeighborEdge(dst, rels.Count, kinds, isInverted));
            inMap[dst].Add(new NeighborEdge(src, rels.Count, kinds, isInverted));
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
        var foldedUtilities = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var limit = query.UnlimitedHops ? int.MaxValue : Math.Max(1, query.MaxHops);
        var dirLabel = dir == FeatureMapDirection.Incoming ? "incoming" : "outgoing";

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
                    if (!foldedUtilities.TryGetValue(next, out var callers))
                    {
                        callers = new HashSet<string>(StringComparer.Ordinal);
                        foldedUtilities[next] = callers;
                    }

                    callers.Add(current);
                    continue;
                }

                if (distances.ContainsKey(next))
                {
                    continue;
                }

                distances[next] = d + 1;
                parentSteps[next] = new FeatureMapPathStep(
                    FromId: current,
                    ToId: next,
                    IsBridge: edge.IsInvertedFlow,
                    Kinds: edge.Kinds,
                    Weight: edge.Weight,
                    Direction: dirLabel);
                queue.Enqueue(next);
            }
        }

        return new BfsResult(distances, parentSteps, foldedUtilities);
    }

    /// <summary>
    ///     Builds deduplicated Subway edges between reached stations, cleanly separating:
    ///     - <c>forward</c>: strictly increasing hop (<c>hop(from) &lt; hop(to)</c>)
    ///     - <c>sameHop</c>: peer dependency within the same hop column (<c>hop(from) == hop(to)</c>)
    ///     - <c>backward</c>: true backward/cycle edge (<c>hop(from) &gt; hop(to)</c>)
    /// </summary>
    private static List<FeatureMapSubwayEdge> BuildSubwayEdges(
        DirectedAdjacency graph,
        IReadOnlyDictionary<string, int> distances,
        FeatureMapDirection mode)
    {
        var edges = new List<FeatureMapSubwayEdge>();
        var seen = new HashSet<(string From, string To, bool IsBridge)>();

        foreach (var depSourceId in distances.Keys)
        {
            var depSourceHop = distances[depSourceId];

            foreach (var edge in graph.Out[depSourceId])
            {
                var depTargetId = edge.TargetId;
                if (!distances.TryGetValue(depTargetId, out var depTargetHop))
                {
                    continue;
                }

                string fromId;
                string toId;
                int fromHop;
                int toHop;
                bool arrowPointsToFrom;

                if (mode == FeatureMapDirection.Incoming)
                {
                    fromId = depTargetId;
                    toId = depSourceId;
                    fromHop = depTargetHop;
                    toHop = depSourceHop;
                    arrowPointsToFrom = true;
                }
                else
                {
                    fromId = depSourceId;
                    toId = depTargetId;
                    fromHop = depSourceHop;
                    toHop = depTargetHop;
                    arrowPointsToFrom = false;
                }

                if (!seen.Add((fromId, toId, edge.IsInvertedFlow)))
                {
                    continue;
                }

                var category = toHop > fromHop
                    ? "forward"
                    : (toHop == fromHop ? "sameHop" : "backward");

                edges.Add(new FeatureMapSubwayEdge(
                    FromId: fromId,
                    ToId: toId,
                    DependencySourceId: depSourceId,
                    DependencyTargetId: depTargetId,
                    IsBridge: edge.IsInvertedFlow,
                    Kinds: edge.Kinds,
                    Weight: edge.Weight,
                    Category: category,
                    ArrowPointsToFrom: arrowPointsToFrom));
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
                FromIds: kv.Value.FromIds.OrderBy(id => id, StringComparer.Ordinal).ToList(),
                Kinds: kv.Value.Kinds
                    .OrderBy(k => Enum.TryParse<RelationshipType>(k, out var rt)
                        ? FeatureMapModelBuilder.GetRelationshipPriority(rt)
                        : 8)
                    .ThenBy(k => k, StringComparer.Ordinal)
                    .ToList(),
                Weight: kv.Value.Weight,
                IsBridge: kv.Value.IsBridge,
                IsCycle: kv.Value.IsCycle))
            .OrderByDescending(i => i.Weight)
            .ThenBy(i => i.TypeId, StringComparer.Ordinal)
            .ToList();
    }

    private sealed record NeighborEdge(string TargetId, int Weight, IReadOnlyList<string> Kinds, bool IsInvertedFlow);

    private sealed record DirectedAdjacency(
        Dictionary<string, List<NeighborEdge>> Out,
        Dictionary<string, List<NeighborEdge>> In,
        Dictionary<(string Source, string Target, bool IsInverted), List<Relationship>> Relationships);

    private sealed record BfsResult(
        Dictionary<string, int> Distances,
        Dictionary<string, FeatureMapPathStep> ParentSteps,
        Dictionary<string, HashSet<string>> FoldedUtilities);

    private sealed class TraceAccumulator(bool isBridge, bool isCycle)
    {
        public int Weight { get; set; }
        public HashSet<string> FromIds { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Kinds { get; } = new(StringComparer.Ordinal);
        public bool IsBridge { get; } = isBridge;
        public bool IsCycle { get; } = isCycle;
    }
}
