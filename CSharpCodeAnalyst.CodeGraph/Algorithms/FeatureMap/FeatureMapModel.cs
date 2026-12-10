namespace CSharpCodeAnalyst.CodeGraph.Algorithms.FeatureMap;

/// <summary>
///     UI-free, type-level projection of a <see cref="Graph.CodeGraph" /> tailored for interactive
///     feature exploration (Macro-Map with Hop-Wave Spotlight, 2D Swimlane Subway Map, and Expanding
///     Trace Columns).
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
