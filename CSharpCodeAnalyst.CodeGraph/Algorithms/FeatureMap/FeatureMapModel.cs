namespace CSharpCodeAnalyst.CodeGraph.Algorithms.FeatureMap;

/// <summary>Traversal direction for the Feature Map spotlight and flow views.</summary>
public enum FeatureMapDirection
{
    /// <summary>Follow outgoing dependencies from the start type ("What does this feature use?").</summary>
    Outgoing,

    /// <summary>Follow incoming dependencies to the start type ("Who depends on / reaches this type?").</summary>
    Incoming,

    /// <summary>Combine both directions and highlight mutually reachable types (cycles).</summary>
    Both
}

/// <summary>
///     UI-free, type-level projection of a <see cref="Graph.CodeGraph" /> tailored for interactive
///     feature exploration (Treemap Spotlight, 2D Swimlane Subway Map, and Expanding Trace Columns).
/// </summary>
public sealed class FeatureMapModel
{
    public required IReadOnlyList<FeatureMapType> Types { get; init; }

    public required IReadOnlyList<FeatureMapEdge> Edges { get; init; }

    /// <summary>
    ///     Directed bridge links from an interface to each internal type that implements it
    ///     (<c>IService ⇢ ServiceImpl</c>). Kept separate from compile-time dependency edges so the
    ///     UI can toggle interface-to-implementation traversal on or off live.
    /// </summary>
    public required IReadOnlyList<FeatureMapBridge> InterfaceBridges { get; init; }

    /// <summary>
    ///     Recommended fan-in threshold at or above which a type is treated as shared utility noise
    ///     (e.g. loggers, guards, core model types). Derived from the upper tail of the fan-in
    ///     distribution; <see cref="int.MaxValue" /> when the graph is too small to classify utilities.
    /// </summary>
    public required int DefaultUtilityFanInThreshold { get; init; }

    /// <summary>Number of types currently classified as shared utilities.</summary>
    public int UtilityCount => Types.Count(t => t.IsUtility);

    /// <summary>True when at least one type has source line-of-code metrics available.</summary>
    public required bool HasLocMetrics { get; init; }
}

/// <summary>One internal type node in the Feature Map.</summary>
public sealed record FeatureMapType(
    string Id,
    string Name,
    string FullName,
    string ElementType,
    string ColorHex,
    string AssemblyId,
    string AssemblyName,
    string NamespaceId,
    string NamespaceName,
    int LinesOfCode,
    int MemberCount,
    int FanIn,
    int FanOut,
    bool IsUtility,
    bool HasSourceLocation);

/// <summary>Deduplicated type-level dependency edge (consumer -> provider).</summary>
public sealed record FeatureMapEdge(
    string SourceId,
    string TargetId,
    int Weight,
    IReadOnlyList<string> Kinds);

/// <summary>Synthetic bridge edge from an interface to an implementing type.</summary>
public sealed record FeatureMapBridge(
    string InterfaceId,
    string ImplementationId);

/// <summary>Parameters that define the current Feature Map spotlight traversal.</summary>
public sealed record FeatureMapQuery(
    string? StartTypeId,
    FeatureMapDirection Direction = FeatureMapDirection.Outgoing,
    int MaxHops = 3,
    bool UnlimitedHops = false,
    bool UseInterfaceBridge = true,
    bool FoldUtilities = true,
    IReadOnlySet<string>? MutedTypeIds = null);

/// <summary>One hop along a shortest path discovered by the spotlight BFS.</summary>
public sealed record FeatureMapPathStep(
    string FromId,
    string ToId,
    bool IsBridge,
    IReadOnlyList<string> Kinds,
    int Weight,
    string Direction);

/// <summary>
///     Edge rendered in the 2D Subway view between two reached stations, already classified by
///     hop progression and carrying the real compile-time dependency arrow direction.
/// </summary>
public sealed record FeatureMapSubwayEdge(
    string FromId,
    string ToId,
    string DependencySourceId,
    string DependencyTargetId,
    bool IsBridge,
    IReadOnlyList<string> Kinds,
    int Weight,
    string Category,
    bool ArrowPointsToFrom);

/// <summary>A high-fan-in utility type directly touched by the active spotlight.</summary>
public sealed record FeatureMapUtilityHit(
    string Id,
    string Name,
    string FullName,
    string ElementType,
    int FanIn,
    int TouchedByCount);

/// <summary>Computed result of a <see cref="FeatureMapQuery" />, ready for UI rendering.</summary>
public sealed class FeatureMapSpotlight
{
    public required string StartTypeId { get; init; }

    public required string Direction { get; init; }

    public required IReadOnlyDictionary<string, int> PrimaryDistances { get; init; }

    public required IReadOnlyDictionary<string, int> OutgoingDistances { get; init; }

    public required IReadOnlyDictionary<string, int> IncomingDistances { get; init; }

    public required IReadOnlyList<string> CycleTypeIds { get; init; }

    public required IReadOnlyList<string> TouchedAssemblyIds { get; init; }

    public required IReadOnlyDictionary<string, FeatureMapPathStep> ParentSteps { get; init; }

    public required IReadOnlyList<FeatureMapUtilityHit> FoldedUtilityHits { get; init; }

    public required IReadOnlyList<FeatureMapSubwayEdge> SubwayEdges { get; init; }
}

/// <summary>One row inside an Expanding Trace Column.</summary>
public sealed record FeatureMapTraceItem(
    string TypeId,
    IReadOnlyList<string> Kinds,
    int Weight,
    bool IsBridge,
    bool IsCycle);

/// <summary>Neighbor groups for the next Expanding Trace Column.</summary>
public sealed class FeatureMapTraceNeighbors
{
    public required IReadOnlyList<FeatureMapTraceItem> Bridges { get; init; }

    public required IReadOnlyList<FeatureMapTraceItem> Normal { get; init; }

    public required IReadOnlyList<FeatureMapTraceItem> Utilities { get; init; }
}
