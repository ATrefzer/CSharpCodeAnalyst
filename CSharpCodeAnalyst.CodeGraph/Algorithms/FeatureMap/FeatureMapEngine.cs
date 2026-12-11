using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.CodeGraph.Algorithms.FeatureMap;

/// <summary>
///     Stateful, UI-free exploration engine for the Feature Map. Owns all graph traversal (BFS
///     hop-wave, cycle detection, shortest-path parent pointers, subway edge classification, trace
///     column expansion, and bundled relationship lookup) so the web frontend stays a thin renderer.
/// </summary>
public sealed class FeatureMapEngine
{
    private readonly Dictionary<string, FeatureMapType> _typesById;
    private readonly Dictionary<string, List<NeighborEdge>> _outAdj;
    private readonly Dictionary<string, List<NeighborEdge>> _inAdj;
    private readonly Dictionary<string, List<string>> _bridgeOut;
    private readonly Dictionary<string, List<string>> _bridgeIn;
    private readonly Dictionary<(string Source, string Target), List<Relationship>> _rawRelationships;

    internal FeatureMapEngine(
        FeatureMapModel model,
        Dictionary<(string Source, string Target), List<Relationship>> rawRelationships)
    {
        Model = model;
        _rawRelationships = rawRelationships;
        _typesById = model.Types.ToDictionary(t => t.Id, StringComparer.Ordinal);
        _outAdj = model.Types.ToDictionary(t => t.Id, _ => new List<NeighborEdge>(), StringComparer.Ordinal);
        _inAdj = model.Types.ToDictionary(t => t.Id, _ => new List<NeighborEdge>(), StringComparer.Ordinal);
        _bridgeOut = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        _bridgeIn = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var edge in model.Edges)
        {
            if (_outAdj.TryGetValue(edge.SourceId, out var outList) &&
                _inAdj.TryGetValue(edge.TargetId, out var inList))
            {
                outList.Add(new NeighborEdge(edge.TargetId, edge.Weight, edge.Kinds, IsBridge: false));
                inList.Add(new NeighborEdge(edge.SourceId, edge.Weight, edge.Kinds, IsBridge: false));
            }
        }

        foreach (var bridge in model.InterfaceBridges)
        {
            if (!_typesById.ContainsKey(bridge.InterfaceId) || !_typesById.ContainsKey(bridge.ImplementationId))
            {
                continue;
            }

            if (!_bridgeOut.TryGetValue(bridge.InterfaceId, out var impls))
            {
                impls = [];
                _bridgeOut[bridge.InterfaceId] = impls;
            }

            impls.Add(bridge.ImplementationId);

            if (!_bridgeIn.TryGetValue(bridge.ImplementationId, out var ifaces))
            {
                ifaces = [];
                _bridgeIn[bridge.ImplementationId] = ifaces;
            }

            ifaces.Add(bridge.InterfaceId);
        }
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

        var startId = query.StartTypeId;
        var outRes = RunBfs(startId, FeatureMapDirection.Outgoing, query);
        var inRes = RunBfs(startId, FeatureMapDirection.Incoming, query);

        // Mutual reachability within the active hop window indicates a cycle through Start.
        var cycleIds = new List<string>();
        foreach (var id in outRes.Distances.Keys)
        {
            if (id != startId && inRes.Distances.ContainsKey(id))
            {
                cycleIds.Add(id);
            }
        }

        Dictionary<string, int> primaryDist;
        Dictionary<string, FeatureMapPathStep> parentSteps;
        Dictionary<string, HashSet<string>> foldedUtilities;

        switch (query.Direction)
        {
            case FeatureMapDirection.Outgoing:
                primaryDist = outRes.Distances;
                parentSteps = outRes.ParentSteps;
                foldedUtilities = outRes.FoldedUtilities;
                break;

            case FeatureMapDirection.Incoming:
                primaryDist = inRes.Distances;
                parentSteps = inRes.ParentSteps;
                foldedUtilities = inRes.FoldedUtilities;
                break;

            default:
                primaryDist = new Dictionary<string, int>(outRes.Distances, StringComparer.Ordinal);
                parentSteps = new Dictionary<string, FeatureMapPathStep>(outRes.ParentSteps, StringComparer.Ordinal);
                foldedUtilities = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
                MergeFoldedUtilities(foldedUtilities, outRes.FoldedUtilities);
                MergeFoldedUtilities(foldedUtilities, inRes.FoldedUtilities);

                foreach (var (id, dist) in inRes.Distances)
                {
                    if (!primaryDist.TryGetValue(id, out var existing) || dist < existing)
                    {
                        primaryDist[id] = dist;
                        if (inRes.ParentSteps.TryGetValue(id, out var step))
                        {
                            parentSteps[id] = step;
                        }
                    }
                }

                break;
        }

        var touchedAssemblies = primaryDist.Keys
            .Select(id => _typesById[id].AssemblyId)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var utilityHits = foldedUtilities
            .Select(kv =>
            {
                var t = _typesById[kv.Key];
                return new FeatureMapUtilityHit(t.Id, t.Name, t.FullName, t.ElementType, t.FanIn, kv.Value.Count);
            })
            .OrderByDescending(u => u.FanIn)
            .ThenBy(u => u.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var subwayEdges = BuildSubwayEdges(primaryDist, outRes.Distances, inRes.Distances, query);

        return new FeatureMapSpotlight
        {
            StartTypeId = startId,
            Direction = query.Direction.ToString().ToLowerInvariant(),
            PrimaryDistances = primaryDist,
            OutgoingDistances = outRes.Distances,
            IncomingDistances = inRes.Distances,
            CycleTypeIds = cycleIds,
            TouchedAssemblyIds = touchedAssemblies,
            ParentSteps = parentSteps,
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

        var walkDir = query.Direction == FeatureMapDirection.Incoming
            ? FeatureMapDirection.Incoming
            : FeatureMapDirection.Outgoing;

        var bridges = new Dictionary<string, TraceAccumulator>(StringComparer.Ordinal);
        var normal = new Dictionary<string, TraceAccumulator>(StringComparer.Ordinal);
        var utilities = new Dictionary<string, TraceAccumulator>(StringComparer.Ordinal);

        foreach (var srcId in sourceIds)
        {
            if (!_typesById.ContainsKey(srcId))
            {
                continue;
            }

            foreach (var edge in GetNeighbors(srcId, walkDir, query.UseInterfaceBridge))
            {
                if (IsMuted(edge.TargetId, query))
                {
                    continue;
                }

                var targetBucket = edge.IsBridge
                    ? bridges
                    : (IsFoldedUtility(edge.TargetId, query) ? utilities : normal);

                if (!targetBucket.TryGetValue(edge.TargetId, out var acc))
                {
                    acc = new TraceAccumulator(edge.IsBridge, seenEarlierIds?.Contains(edge.TargetId) ?? false);
                    targetBucket[edge.TargetId] = acc;
                }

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
    ///     Returns the underlying fine-grained <see cref="Relationship" />s between two types so
    ///     clicking an edge in the Subway view can populate the Info Panel exactly like Graph Explorer.
    /// </summary>
    public IReadOnlyList<Relationship> GetEdgeRelationships(string sourceTypeId, string targetTypeId, bool isBridge)
    {
        if (isBridge)
        {
            // Bridge goes Interface -> Implementation, while the underlying Implements relationship
            // goes Implementation -> Interface.
            if (_rawRelationships.TryGetValue((targetTypeId, sourceTypeId), out var implRels))
            {
                var onlyImplements = implRels.Where(r => r.Type == RelationshipType.Implements).ToList();
                return onlyImplements.Count > 0 ? onlyImplements : implRels;
            }

            return [];
        }

        return _rawRelationships.TryGetValue((sourceTypeId, targetTypeId), out var rels)
            ? rels
            : [];
    }

    private BfsResult RunBfs(string startId, FeatureMapDirection dir, FeatureMapQuery query)
    {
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

            foreach (var edge in GetNeighbors(current, dir, query.UseInterfaceBridge))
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
                    IsBridge: edge.IsBridge,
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
    ///     Also records the true compile-time dependency direction so Incoming mode arrows point
    ///     from consumer to provider rather than misleadingly left-to-right.
    /// </summary>
    private List<FeatureMapSubwayEdge> BuildSubwayEdges(
        IReadOnlyDictionary<string, int> distances,
        IReadOnlyDictionary<string, int> outDistances,
        IReadOnlyDictionary<string, int> inDistances,
        FeatureMapQuery query)
    {
        var edges = new List<FeatureMapSubwayEdge>();
        var seen = new HashSet<(string From, string To, bool IsBridge)>();

        // Always inspect edges in the real compile-time dependency direction (consumer -> provider)
        // plus interface bridges (interface -> implementer) when enabled.
        foreach (var sourceId in distances.Keys)
        {
            var sourceHop = distances[sourceId];

            foreach (var edge in _outAdj[sourceId])
            {
                if (!distances.TryGetValue(edge.TargetId, out var targetHop))
                {
                    continue;
                }

                AddSubwayEdge(
                    sourceId, edge.TargetId, sourceHop, targetHop,
                    edge.IsBridge, edge.Kinds, edge.Weight,
                    query.Direction, outDistances, inDistances, seen, edges);
            }

            if (query.UseInterfaceBridge && _bridgeOut.TryGetValue(sourceId, out var implIds))
            {
                foreach (var implId in implIds)
                {
                    if (!distances.TryGetValue(implId, out var implHop))
                    {
                        continue;
                    }

                    AddSubwayEdge(
                        sourceId, implId, sourceHop, implHop,
                        isBridge: true, ["Implements"], weight: 1,
                        query.Direction, outDistances, inDistances, seen, edges);
                }
            }
        }

        return edges;
    }

    private static void AddSubwayEdge(
        string depSourceId,
        string depTargetId,
        int depSourceHop,
        int depTargetHop,
        bool isBridge,
        IReadOnlyList<string> kinds,
        int weight,
        FeatureMapDirection mode,
        IReadOnlyDictionary<string, int> outDistances,
        IReadOnlyDictionary<string, int> inDistances,
        HashSet<(string From, string To, bool IsBridge)> seen,
        List<FeatureMapSubwayEdge> targetList)
    {
        // Determine whether this edge progresses along the Incoming wave (provider on left, consumer on right,
        // arrow pointing back left toward provider) or along the Outgoing wave (consumer on left, provider on right).
        var treatAsIncoming = mode == FeatureMapDirection.Incoming;
        if (mode == FeatureMapDirection.Both && !isBridge)
        {
            var isOutForward = false;
            var isOutBackward = false;
            if (outDistances.TryGetValue(depSourceId, out var os) &&
                outDistances.TryGetValue(depTargetId, out var ot))
            {
                isOutForward = ot > os;
                isOutBackward = ot < os;
            }

            var isInForward = inDistances.TryGetValue(depTargetId, out var it) &&
                              inDistances.TryGetValue(depSourceId, out var isrc) &&
                              isrc > it;

            // In Both mode, an incoming caller (e.g. Caller@Hop1 -> Start@Hop0) is a normal incoming
            // edge, NOT a backward cycle edge — unless both endpoints already form a cycle in Outgoing.
            if (isInForward && !isOutForward && !isOutBackward)
            {
                treatAsIncoming = true;
            }
        }

        string fromId;
        string toId;
        int fromHop;
        int toHop;
        bool arrowPointsToFrom;

        if (treatAsIncoming)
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

        if (!seen.Add((fromId, toId, isBridge)))
        {
            return;
        }

        var category = toHop > fromHop
            ? "forward"
            : (toHop == fromHop ? "sameHop" : "backward");

        targetList.Add(new FeatureMapSubwayEdge(
            FromId: fromId,
            ToId: toId,
            DependencySourceId: depSourceId,
            DependencyTargetId: depTargetId,
            IsBridge: isBridge,
            Kinds: kinds,
            Weight: weight,
            Category: category,
            ArrowPointsToFrom: arrowPointsToFrom));
    }

    private IEnumerable<NeighborEdge> GetNeighbors(string nodeId, FeatureMapDirection dir, bool useInterfaceBridge)
    {
        var seen = new HashSet<(string TargetId, bool IsBridge)>();

        if (dir == FeatureMapDirection.Outgoing)
        {
            foreach (var e in _outAdj[nodeId])
            {
                if (e.TargetId != nodeId && seen.Add((e.TargetId, false)))
                {
                    yield return e;
                }
            }

            if (useInterfaceBridge && _bridgeOut.TryGetValue(nodeId, out var impls))
            {
                foreach (var implId in impls)
                {
                    if (implId != nodeId && seen.Add((implId, true)))
                    {
                        yield return new NeighborEdge(implId, 1, ["Implements"], IsBridge: true);
                    }
                }
            }
        }
        else if (dir == FeatureMapDirection.Incoming)
        {
            foreach (var e in _inAdj[nodeId])
            {
                if (e.TargetId != nodeId && seen.Add((e.TargetId, false)))
                {
                    yield return e;
                }
            }

            if (useInterfaceBridge && _bridgeIn.TryGetValue(nodeId, out var ifaces))
            {
                foreach (var ifaceId in ifaces)
                {
                    if (ifaceId != nodeId && seen.Add((ifaceId, true)))
                    {
                        yield return new NeighborEdge(ifaceId, 1, ["Implements"], IsBridge: true);
                    }
                }
            }
        }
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

    private static void MergeFoldedUtilities(
        Dictionary<string, HashSet<string>> target,
        Dictionary<string, HashSet<string>> source)
    {
        foreach (var (id, callers) in source)
        {
            if (!target.TryGetValue(id, out var existing))
            {
                existing = new HashSet<string>(StringComparer.Ordinal);
                target[id] = existing;
            }

            existing.UnionWith(callers);
        }
    }

    private static List<FeatureMapTraceItem> MaterializeTraceItems(Dictionary<string, TraceAccumulator> bucket)
    {
        return bucket
            .Select(kv => new FeatureMapTraceItem(
                TypeId: kv.Key,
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

    private sealed record NeighborEdge(string TargetId, int Weight, IReadOnlyList<string> Kinds, bool IsBridge);

    private sealed record BfsResult(
        Dictionary<string, int> Distances,
        Dictionary<string, FeatureMapPathStep> ParentSteps,
        Dictionary<string, HashSet<string>> FoldedUtilities);

    private sealed class TraceAccumulator(bool isBridge, bool isCycle)
    {
        public int Weight { get; set; }
        public HashSet<string> Kinds { get; } = new(StringComparer.Ordinal);
        public bool IsBridge { get; } = isBridge;
        public bool IsCycle { get; } = isCycle;
    }
}
