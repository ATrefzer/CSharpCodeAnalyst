namespace CSharpCodeAnalyst.CodeGraph.Algorithms.FeatureMap;

/// <summary>Traversal direction for the Feature Map spotlight and flow views.</summary>
public enum FeatureMapDirection
{
    /// <summary>Follow outgoing dependencies from the start type ("What does this feature use?").</summary>
    Outgoing,

    /// <summary>Follow incoming dependencies to the start type ("Who depends on / reaches this type?").</summary>
    Incoming
}

/// <summary>How a Subway edge relates the hop distances of its two stations.</summary>
public enum FeatureMapEdgeCategory
{
    /// <summary>Strictly increasing hop: <c>hop(from) &lt; hop(to)</c>.</summary>
    Forward,

    /// <summary>Peer dependency within the same hop column: <c>hop(from) == hop(to)</c>.</summary>
    SameHop,

    /// <summary>Backward / cycle edge: <c>hop(from) &gt; hop(to)</c>.</summary>
    Backward
}

/// <summary>
///     UI-free, type-level projection of a <see cref="Graph.CodeGraph" /> tailored for interactive
///     feature exploration (Treemap Spotlight, 2D Swimlane Subway Map, and Expanding Trace Columns).
///     The edges themselves live in <see cref="FeatureMapEngine" />, which owns all traversal.
/// </summary>
public sealed class FeatureMapModel
{
    public required IReadOnlyList<FeatureMapType> Types { get; init; }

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

/// <summary>Parameters that define the current Feature Map spotlight traversal.</summary>
public sealed record FeatureMapQuery(
    string? StartTypeId,
    FeatureMapDirection Direction = FeatureMapDirection.Outgoing,
    int MaxHops = 3,
    bool UnlimitedHops = false,
    bool ShowFlow = true,
    bool FoldUtilities = true,
    IReadOnlySet<string>? MutedTypeIds = null);

/// <summary>One hop along a shortest path discovered by the spotlight BFS.</summary>
/// <param name="IsInvertedFlow">See <see cref="FeatureMapSubwayEdge.IsInvertedFlow" />.</param>
public sealed record FeatureMapPathStep(
    string FromId,
    string ToId,
    bool IsInvertedFlow,
    IReadOnlyList<string> Kinds,
    int Weight,
    FeatureMapDirection Direction);

/// <summary>
///     Edge rendered in the 2D Subway view between two reached stations, already classified by
///     hop progression and carrying the real compile-time dependency arrow direction.
/// </summary>
/// <param name="IsInvertedFlow">
///     The edge is drawn against its dependency direction to show the data flow: in the Flow projection
///     <c>Impl → Interface</c> (<see cref="Graph.RelationshipType.Implements" />) becomes
///     <c>Interface ⇢ Impl</c>. <see cref="DependencySourceId" /> is then the interface. Never set in the
///     static projection.
/// </param>
public sealed record FeatureMapSubwayEdge(
    string FromId,
    string ToId,
    string DependencySourceId,
    string DependencyTargetId,
    bool IsInvertedFlow,
    IReadOnlyList<string> Kinds,
    int Weight,
    FeatureMapEdgeCategory Category,
    bool ArrowPointsToFrom);

/// <summary>A high-fan-in utility type directly touched by the active spotlight.</summary>
public sealed record FeatureMapUtilityHit(
    string Id,
    string Name,
    string FullName,
    string ElementType,
    int FanIn);

/// <summary>Computed result of a <see cref="FeatureMapQuery" />, ready for UI rendering.</summary>
public sealed class FeatureMapSpotlight
{
    public required string StartTypeId { get; init; }

    public required FeatureMapDirection Direction { get; init; }

    public required IReadOnlyDictionary<string, int> PrimaryDistances { get; init; }

    public required IReadOnlyList<string> CycleTypeIds { get; init; }

    public required IReadOnlyList<string> TouchedAssemblyIds { get; init; }

    public required IReadOnlyDictionary<string, FeatureMapPathStep> ParentSteps { get; init; }

    public required IReadOnlyList<FeatureMapUtilityHit> FoldedUtilityHits { get; init; }

    public required IReadOnlyList<FeatureMapSubwayEdge> SubwayEdges { get; init; }
}

/// <summary>
///     The single edge between one selected type of the previous column and a trace item, so a
///     connector line shows its own relationship kinds, weight and flow direction even when several
///     source types are selected (Ctrl+Click).
/// </summary>
public sealed record FeatureMapTraceLink(
    string FromId,
    IReadOnlyList<string> Kinds,
    int Weight,
    bool IsInvertedFlow);

/// <summary>One row inside an Expanding Trace Column.</summary>
/// <param name="Links">One entry per selected source type that reaches this row, ordered by source id.</param>
/// <param name="Kinds">Union of the kinds over all <paramref name="Links" /> (row badge).</param>
/// <param name="Weight">Sum of the weights over all <paramref name="Links" /> (row badge).</param>
/// <param name="IsInvertedFlow">See <see cref="FeatureMapSubwayEdge.IsInvertedFlow" />.</param>
/// <param name="IsCycle">The type was already selected in an earlier column of the trail.</param>
public sealed record FeatureMapTraceItem(
    string TypeId,
    IReadOnlyList<FeatureMapTraceLink> Links,
    IReadOnlyList<string> Kinds,
    int Weight,
    bool IsInvertedFlow,
    bool IsCycle);

/// <summary>
///     Neighbor groups for the next Expanding Trace Column. <see cref="InvertedFlow" /> holds the types
///     reached over an inverted <c>Implements</c> edge (the implementations of an interface in Outgoing mode).
/// </summary>
public sealed class FeatureMapTraceNeighbors
{
    public required IReadOnlyList<FeatureMapTraceItem> InvertedFlow { get; init; }

    public required IReadOnlyList<FeatureMapTraceItem> Normal { get; init; }

    public required IReadOnlyList<FeatureMapTraceItem> Utilities { get; init; }
}
