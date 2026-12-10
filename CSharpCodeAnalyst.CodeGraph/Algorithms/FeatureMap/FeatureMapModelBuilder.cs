using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.CodeGraph.Metrics;

namespace CSharpCodeAnalyst.CodeGraph.Algorithms.FeatureMap;

/// <summary>
///     Builds a <see cref="FeatureMapModel" /> from a <see cref="Graph.CodeGraph" /> and optional
///     <see cref="MetricStore" />.
///     <para>
///         Follows the same type-lifting semantics as <see cref="Metrics.TypeGraph" />: only internal
///         types are included, fine-grained member relationships are lifted to their containing types,
///         self-edges and non-dependency relationships are dropped, and parallel edges are aggregated
///         with their count and distinct relationship kinds.
///     </para>
/// </summary>
public static class FeatureMapModelBuilder
{
    private const int MinTypesForUtilityDetection = 12;
    private const int MinUtilityFanInFloor = 6;
    private const double UtilityPercentile = 0.94;

    public static FeatureMapModel Build(Graph.CodeGraph graph, MetricStore? metricStore = null)
    {
        ArgumentNullException.ThrowIfNull(graph);

        var internalTypes = graph.Nodes.Values
            .Where(n => n.IsType() && !n.IsExternal)
            .OrderBy(n => n.FullName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (internalTypes.Count == 0)
        {
            return new FeatureMapModel
            {
                Types = [],
                Edges = [],
                InterfaceBridges = [],
                DefaultUtilityFanInThreshold = int.MaxValue,
                HasLocMetrics = false
            };
        }

        var typeIds = internalTypes.Select(t => t.Id).ToHashSet();

        // Aggregate fine-grained dependency relationships onto (sourceType -> targetType) pairs,
        // and simultaneously collect interface implementation bridges (interface -> implementer).
        var edgeAccumulators = new Dictionary<(string Source, string Target), EdgeAccumulator>();
        var bridgeSet = new HashSet<(string InterfaceId, string ImplementationId)>();

        foreach (var relationship in graph.GetAllRelationships())
        {
            if (!relationship.Type.IsDependency())
            {
                continue;
            }

            var sourceType = FindContainingType(graph, relationship.SourceId);
            var targetType = FindContainingType(graph, relationship.TargetId);
            if (sourceType is null || targetType is null || sourceType.Id == targetType.Id)
            {
                continue;
            }

            if (!typeIds.Contains(sourceType.Id) || !typeIds.Contains(targetType.Id))
            {
                continue;
            }

            var key = (sourceType.Id, targetType.Id);
            if (!edgeAccumulators.TryGetValue(key, out var acc))
            {
                acc = new EdgeAccumulator();
                edgeAccumulators[key] = acc;
            }

            acc.Weight++;
            acc.Kinds.Add(relationship.Type);

            if (relationship.Type == RelationshipType.Implements &&
                targetType.ElementType == CodeElementType.Interface)
            {
                bridgeSet.Add((targetType.Id, sourceType.Id));
            }
        }

        var fanIn = typeIds.ToDictionary(id => id, _ => 0);
        var fanOut = typeIds.ToDictionary(id => id, _ => 0);

        var edges = new List<FeatureMapEdge>(edgeAccumulators.Count);
        foreach (var ((sourceId, targetId), acc) in edgeAccumulators
                     .OrderBy(kv => kv.Key.Source, StringComparer.Ordinal)
                     .ThenBy(kv => kv.Key.Target, StringComparer.Ordinal))
        {
            fanOut[sourceId]++;
            fanIn[targetId]++;

            var kinds = acc.Kinds
                .OrderBy(k => k)
                .Select(k => k.ToString())
                .ToList();

            edges.Add(new FeatureMapEdge(sourceId, targetId, acc.Weight, kinds));
        }

        var utilityThreshold = ComputeUtilityThreshold(fanIn.Values);

        var hasAnyLoc = false;
        var types = new List<FeatureMapType>(internalTypes.Count);
        foreach (var type in internalTypes)
        {
            var assembly = type.AssemblyOf();
            var ns = FindContainingNamespace(type);
            var (loc, memberCount) = MeasureOwnMembers(type, metricStore);
            if (loc > 0)
            {
                hasAnyLoc = true;
            }

            var assemblyId = assembly?.Id ?? "__default_assembly__";
            var assemblyName = assembly?.Name ?? "(Default)";
            var namespaceId = ns?.Id ?? $"{assemblyId}::__global__";
            var namespaceName = FormatNamespaceName(ns, assemblyName);

            var typeFanIn = fanIn[type.Id];
            var typeFanOut = fanOut[type.Id];

            types.Add(new FeatureMapType(
                Id: type.Id,
                Name: type.Name,
                FullName: type.GetFullPath(omitGlobalNamespace: true),
                ElementType: type.ElementType.ToString(),
                AssemblyId: assemblyId,
                AssemblyName: assemblyName,
                NamespaceId: namespaceId,
                NamespaceName: namespaceName,
                LinesOfCode: loc,
                MemberCount: memberCount,
                FanIn: typeFanIn,
                FanOut: typeFanOut,
                IsUtility: typeFanIn >= utilityThreshold,
                HasSourceLocation: type.SourceLocations.Count > 0));
        }

        var bridges = bridgeSet
            .OrderBy(b => b.InterfaceId, StringComparer.Ordinal)
            .ThenBy(b => b.ImplementationId, StringComparer.Ordinal)
            .Select(b => new FeatureMapBridge(b.InterfaceId, b.ImplementationId))
            .ToList();

        return new FeatureMapModel
        {
            Types = types,
            Edges = edges,
            InterfaceBridges = bridges,
            DefaultUtilityFanInThreshold = utilityThreshold,
            HasLocMetrics = hasAnyLoc
        };
    }

    /// <summary>
    ///     Resolves an arbitrary code element (such as a method or field selected in the tree) to its
    ///     containing internal type id, or null when the element sits above the type level or is external.
    /// </summary>
    public static string? ResolveContainingInternalTypeId(Graph.CodeGraph graph, string elementId)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var type = FindContainingType(graph, elementId);
        return type is { IsExternal: false } ? type.Id : null;
    }

    private static int ComputeUtilityThreshold(IEnumerable<int> fanInValues)
    {
        var sorted = fanInValues.OrderBy(v => v).ToList();
        if (sorted.Count < MinTypesForUtilityDetection)
        {
            return int.MaxValue;
        }

        var index = Math.Clamp((int)Math.Floor((sorted.Count - 1) * UtilityPercentile), 0, sorted.Count - 1);
        var percentileValue = sorted[index];
        return Math.Max(percentileValue, MinUtilityFanInFloor);
    }

    private static CodeElement? FindContainingType(Graph.CodeGraph graph, string elementId)
    {
        var current = graph.TryGetCodeElement(elementId);
        while (current is not null && !current.IsType())
        {
            current = current.Parent;
        }

        return current;
    }

    private static CodeElement? FindContainingNamespace(CodeElement element)
    {
        var current = element.Parent;
        while (current is not null)
        {
            if (current.ElementType == CodeElementType.Namespace)
            {
                return current;
            }

            current = current.Parent;
        }

        return null;
    }

    private static string FormatNamespaceName(CodeElement? ns, string assemblyName)
    {
        if (ns is null)
        {
            return "(global)";
        }

        if (ns.Parent?.ElementType == CodeElementType.Assembly &&
            ns.Name == CodeElement.GlobalNamespaceName)
        {
            return "(global)";
        }

        // Collect all namespace segments from assembly down to this namespace.
        var segments = new List<string>();
        var current = ns;
        while (current is not null && current.ElementType == CodeElementType.Namespace)
        {
            if (!(current.Parent?.ElementType == CodeElementType.Assembly &&
                  current.Name == CodeElement.GlobalNamespaceName))
            {
                segments.Add(current.Name);
            }

            current = current.Parent;
        }

        segments.Reverse();
        if (segments.Count == 0)
        {
            return "(global)";
        }

        var full = string.Join(".", segments);

        // Trim redundant assembly prefix when it matches exactly so labels stay compact inside
        // their assembly lane (e.g. "CSharpCodeAnalyst.Features.Graph" -> "Features.Graph").
        if (full.StartsWith(assemblyName + ".", StringComparison.Ordinal))
        {
            return full[(assemblyName.Length + 1)..];
        }

        return full;
    }

    /// <summary>
    ///     Sums code lines and counts non-type members belonging directly to <paramref name="type" />.
    ///     Stops descending at nested types so outer types do not double-count nested types' metrics.
    /// </summary>
    private static (int LinesOfCode, int MemberCount) MeasureOwnMembers(CodeElement type, MetricStore? metricStore)
    {
        var loc = metricStore?.TryGet(type.Id)?.CodeLines ?? 0;
        var members = 0;

        var stack = new Stack<CodeElement>();
        foreach (var child in type.Children)
        {
            if (!child.IsType())
            {
                stack.Push(child);
            }
        }

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            members++;

            var metrics = metricStore?.TryGet(current.Id);
            if (metrics is not null)
            {
                loc += metrics.CodeLines;
            }

            foreach (var child in current.Children)
            {
                if (!child.IsType())
                {
                    stack.Push(child);
                }
            }
        }

        return (loc, members);
    }

    private sealed class EdgeAccumulator
    {
        public int Weight { get; set; }
        public HashSet<RelationshipType> Kinds { get; } = [];
    }
}
