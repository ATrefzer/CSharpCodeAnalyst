using CSharpCodeAnalyst.CodeGraph.Algorithms.Metrics;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.CodeGraph.Metrics;

namespace CSharpCodeAnalyst.CodeGraph.Algorithms.FeatureMap;

/// <summary>
///     Builds a <see cref="FeatureMapModel" /> (and <see cref="FeatureMapEngine" />) from a
///     <see cref="Graph.CodeGraph" /> and optional <see cref="MetricStore" />.
///     <para>
///         Uses the type lifting of <see cref="TypeGraph.LiftDependencies" />: only internal types are
///         included, fine-grained member relationships are lifted to their containing types, and
///         self-edges and non-dependency relationships are dropped. Unlike <see cref="TypeGraph" />, the
///         underlying relationships of each type pair are kept for weights, kinds and edge inspection.
///     </para>
/// </summary>
public static class FeatureMapModelBuilder
{
    private const int MinTypesForUtilityDetection = 12;
    private const int MinUtilityFanInFloor = 6;
    private const double MaxUtilityRatio = 0.06;

    public static FeatureMapModel Build(Graph.CodeGraph graph, MetricStore? metricStore = null)
    {
        return BuildEngine(graph, metricStore).Model;
    }

    public static FeatureMapEngine BuildEngine(Graph.CodeGraph graph, MetricStore? metricStore = null)
    {
        ArgumentNullException.ThrowIfNull(graph);

        var internalTypes = graph.Nodes.Values
            .Where(n => n.IsType() && !n.IsExternal)
            .OrderBy(n => n.FullName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var typeIds = internalTypes.Select(t => t.Id).ToHashSet();

        // Same lifting as TypeGraph, but keep the underlying relationships per (sourceType -> targetType)
        // pair: the engine derives weights and kinds from them and shows them on edge inspection.
        var rawRelationships = new Dictionary<(string Source, string Target), List<Relationship>>();
        foreach (var (sourceTypeId, targetTypeId, relationship) in TypeGraph.LiftDependencies(graph))
        {
            if (sourceTypeId == targetTypeId || !typeIds.Contains(sourceTypeId) || !typeIds.Contains(targetTypeId))
            {
                continue;
            }

            var key = (sourceTypeId, targetTypeId);
            if (!rawRelationships.TryGetValue(key, out var list))
            {
                list = [];
                rawRelationships[key] = list;
            }

            list.Add(relationship);
        }

        var fanIn = typeIds.ToDictionary(id => id, _ => 0);
        var fanOut = typeIds.ToDictionary(id => id, _ => 0);
        foreach (var (sourceId, targetId) in rawRelationships.Keys)
        {
            fanOut[sourceId]++;
            fanIn[targetId]++;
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
            var namespaceName = FormatNamespaceName(ns);
            var fullName = FormatCleanFullName(type, assemblyName);

            var typeFanIn = fanIn[type.Id];
            var typeFanOut = fanOut[type.Id];

            types.Add(new FeatureMapType(
                Id: type.Id,
                Name: type.Name,
                FullName: fullName,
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

        var model = new FeatureMapModel
        {
            Types = types,
            DefaultUtilityFanInThreshold = utilityThreshold,
            HasLocMetrics = hasAnyLoc
        };

        return new FeatureMapEngine(model, rawRelationships);
    }

    /// <summary>
    ///     Resolves an arbitrary code element (such as a method or field selected in the tree) to its
    ///     containing internal type id, or null when the element sits above the type level or is external.
    /// </summary>
    public static string? ResolveContainingInternalTypeId(Graph.CodeGraph graph, string elementId)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var type = graph.TryGetCodeElement(elementId).ContainingTypeOrSelf();
        return type is { IsExternal: false } ? type.Id : null;
    }

    /// <summary>
    ///     Explicit priority order when a pair of types shares multiple relationship kinds, so the
    ///     most informative runtime/structural link leads (e.g. Calls before Uses).
    /// </summary>
    internal static int GetRelationshipPriority(RelationshipType type)
    {
        return type switch
        {
            RelationshipType.Calls => 0,
            RelationshipType.Creates => 1,
            RelationshipType.Implements => 2,
            RelationshipType.Inherits => 3,
            RelationshipType.Invokes => 4,
            RelationshipType.Overrides => 5,
            RelationshipType.Uses => 6,
            RelationshipType.UsesAttribute => 7,
            _ => 8
        };
    }

    /// <summary>
    ///     Picks the smallest fan-in threshold &gt;= <see cref="MinUtilityFanInFloor" /> such that at
    ///     most ~6 % of all types are classified as utilities. Bumping past ties ensures a common
    ///     small fan-in (e.g. 6) cannot sweep hundreds of ordinary types into the utility bucket.
    /// </summary>
    private static int ComputeUtilityThreshold(IEnumerable<int> fanInValues)
    {
        var sorted = fanInValues.OrderBy(v => v).ToList();
        if (sorted.Count < MinTypesForUtilityDetection)
        {
            return int.MaxValue;
        }

        var maxUtilities = Math.Max(1, (int)Math.Floor(sorted.Count * MaxUtilityRatio));
        var candidateIndex = Math.Clamp(sorted.Count - maxUtilities, 0, sorted.Count - 1);
        var candidate = Math.Max(sorted[candidateIndex], MinUtilityFanInFloor);

        // If ties at 'candidate' would push the utility count above our cap, bump past the tie.
        while (CountAtLeast(sorted, candidate) > maxUtilities)
        {
            candidate++;
        }

        return CountAtLeast(sorted, candidate) == 0 ? int.MaxValue : candidate;
    }

    private static int CountAtLeast(List<int> sortedAscending, int threshold)
    {
        var lo = 0;
        var hi = sortedAscending.Count;
        while (lo < hi)
        {
            var mid = lo + (hi - lo) / 2;
            if (sortedAscending[mid] < threshold)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        return sortedAscending.Count - lo;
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

    private static string FormatCleanFullName(CodeElement type, string assemblyName)
    {
        var raw = type.GetFullPath(omitGlobalNamespace: true);
        var doubledPrefix = assemblyName + "." + assemblyName + ".";
        if (raw.StartsWith(doubledPrefix, StringComparison.Ordinal))
        {
            return raw[(assemblyName.Length + 1)..];
        }

        return raw;
    }

    private static string FormatNamespaceName(CodeElement? ns)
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

        return string.Join(".", segments);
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

}
