using System.Globalization;
using CSharpCodeAnalyst.CodeGraph.Algorithms.Metrics;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.CodeGraph.Metrics;

namespace CSharpCodeAnalyst.CodeGraph.Queries;

/// <summary>
///     Default pass-through query returning every element in the graph sorted by full name.
/// </summary>
public sealed class AllElementsQuery : ICodeGraphQuery
{
    public const string QueryId = "all";

    public string Id => QueryId;
    public string Name => "All elements";
    public string Category => string.Empty;
    public string Description => "Shows every element in the code graph.";
    public string? DetailsHeader => null;

    public CodeQueryResult Execute(CodeQueryContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Graph);

        var matches = new List<CodeQueryMatch>(context.Graph.Nodes.Count);
        foreach (var node in context.Graph.Nodes.Values.OrderBy(n => n.FullName, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            matches.Add(new CodeQueryMatch(node));
        }

        return new CodeQueryResult(matches);
    }
}

/// <summary>
///     Finds likely application entry points: Main methods, top-level statements, WPF/ASP.NET
///     startup hooks, hosted/background services, and serverless functions.
/// </summary>
public sealed class EntryPointsQuery : ICodeGraphQuery
{
    public const string QueryId = "entry-points";

    private static readonly HashSet<string> FunctionAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Function",
        "FunctionName"
    };

    private static readonly HashSet<string> HostedServiceBases = new(StringComparer.Ordinal)
    {
        "IHostedService",
        "BackgroundService"
    };

    public string Id => QueryId;
    public string Name => "Entry points";
    public string Category => "Explore";
    public string Description => "Main methods, top-level statements, app startup hooks, hosted services, and serverless functions.";
    public string? DetailsHeader => "Kind";

    public CodeQueryResult Execute(CodeQueryContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Graph);

        var graph = context.Graph;
        var matches = new List<CodeQueryMatch>();

        foreach (var node in graph.Nodes.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (node.IsExternal)
            {
                continue;
            }

            if (TryClassifyEntryPoint(graph, node, out var kind, out var priority))
            {
                matches.Add(new CodeQueryMatch(node, kind, priority));
            }
        }

        matches.Sort(CompareBySortValueDescThenName);
        return new CodeQueryResult(matches);
    }

    private static bool TryClassifyEntryPoint(
        Graph.CodeGraph graph,
        CodeElement element,
        out string kind,
        out double priority)
    {
        if (element.ElementType == CodeElementType.Method &&
            (element.Name == "Main" || element.Name == "<Main>$"))
        {
            if (element.IsGenerated)
            {
                kind = "Main (generated)";
                priority = 20;
            }
            else
            {
                kind = "Main";
                priority = 100;
            }

            return true;
        }

        if (element is { ElementType: CodeElementType.Class, Name: "GlobalStatements" } &&
            (element.Parent?.ElementType == CodeElementType.Assembly ||
             element.Parent is { ElementType: CodeElementType.Namespace, Name: CodeElement.GlobalNamespaceName }))
        {
            kind = "Top-level statements";
            priority = 95;
            return true;
        }

        if (element is { ElementType: CodeElementType.Method, Name: "OnStartup" } &&
            element.Parent is { ElementType: CodeElementType.Class, Name: "App" })
        {
            kind = "App startup";
            priority = 90;
            return true;
        }

        if (element is { ElementType: CodeElementType.Method, Name: "Configure" or "ConfigureServices" } &&
            element.Parent is { ElementType: CodeElementType.Class, Name: "Startup" })
        {
            kind = "Startup";
            priority = 85;
            return true;
        }

        if (element.ElementType == CodeElementType.Method &&
            QueryHelpers.FindMatchingAttributes(element, FunctionAttributes).Count > 0)
        {
            kind = "Function";
            priority = 80;
            return true;
        }

        if (element.ElementType == CodeElementType.Class && !element.IsGenerated &&
            HasBaseOrInterfaceNamed(graph, element, HostedServiceBases))
        {
            kind = "Hosted service";
            priority = 70;
            return true;
        }

        kind = string.Empty;
        priority = 0;
        return false;
    }

    private static bool HasBaseOrInterfaceNamed(
        Graph.CodeGraph graph,
        CodeElement type,
        HashSet<string> targetNames)
    {
        foreach (var rel in type.Relationships)
        {
            if (rel.Type is not (RelationshipType.Inherits or RelationshipType.Implements))
            {
                continue;
            }

            var target = graph.TryGetCodeElement(rel.TargetId);
            if (target != null && targetNames.Contains(target.Name))
            {
                return true;
            }
        }

        return false;
    }

    private static int CompareBySortValueDescThenName(CodeQueryMatch a, CodeQueryMatch b)
    {
        var cmp = b.SortValue.CompareTo(a.SortValue);
        return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Element.FullName, b.Element.FullName);
    }
}

/// <summary>
///     Finds web, RPC, SignalR, WCF, GraphQL, and MCP endpoints and controllers via attributes and
///     framework controller base types.
/// </summary>
public sealed class ApiEndpointsQuery : ICodeGraphQuery
{
    public const string QueryId = "api-endpoints";

    private static readonly HashSet<string> EndpointMethodAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "HttpGet",
        "HttpPost",
        "HttpPut",
        "HttpDelete",
        "HttpPatch",
        "HttpHead",
        "HttpOptions",
        "AcceptVerbs",
        "Route",
        "McpServerTool",
        "HubMethodName",
        "OperationContract",
        "WebMethod",
        "Function",
        "FunctionName",
        "Query",
        "Mutation",
        "Subscription"
    };

    private static readonly HashSet<string> EndpointTypeAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "ApiController",
        "Controller",
        "Route",
        "McpServerToolType",
        "ServiceContract"
    };

    private static readonly HashSet<string> ControllerBaseNames = new(StringComparer.Ordinal)
    {
        "Controller",
        "ControllerBase",
        "ApiController",
        "Hub"
    };

    public string Id => QueryId;
    public string Name => "API endpoints & controllers";
    public string Category => "Explore";
    public string Description => "HTTP/REST endpoints, controllers, SignalR hubs, MCP tools, and RPC operations.";
    public string? DetailsHeader => "Endpoint";

    public CodeQueryResult Execute(CodeQueryContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Graph);

        var graph = context.Graph;
        var matches = new List<CodeQueryMatch>();

        foreach (var node in graph.Nodes.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (node.IsExternal || node.IsGenerated)
            {
                continue;
            }

            if (node.ElementType == CodeElementType.Method)
            {
                var attrs = QueryHelpers.FindMatchingAttributes(node, EndpointMethodAttributes);
                if (attrs.Count > 0)
                {
                    matches.Add(new CodeQueryMatch(node, $"[{string.Join(", ", attrs)}]", 100));
                }
            }
            else if (node.IsType())
            {
                var attrs = QueryHelpers.FindMatchingAttributes(node, EndpointTypeAttributes);
                if (attrs.Count > 0)
                {
                    matches.Add(new CodeQueryMatch(node, $"[{string.Join(", ", attrs)}]", 50));
                }
                else if (InheritsControllerOrHub(graph, node, out var baseKind))
                {
                    matches.Add(new CodeQueryMatch(node, baseKind, 40));
                }
            }
        }

        matches.Sort((a, b) =>
        {
            var cmp = b.SortValue.CompareTo(a.SortValue);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Element.FullName, b.Element.FullName);
        });

        return new CodeQueryResult(matches);
    }

    private static bool InheritsControllerOrHub(
        Graph.CodeGraph graph,
        CodeElement type,
        out string kind)
    {
        foreach (var rel in type.Relationships)
        {
            if (rel.Type != RelationshipType.Inherits)
            {
                continue;
            }

            var target = graph.TryGetCodeElement(rel.TargetId);
            if (target == null)
            {
                continue;
            }

            if (ControllerBaseNames.Contains(target.Name) || target.Name.StartsWith("Hub<", StringComparison.Ordinal))
            {
                kind = target.Name.StartsWith("Hub", StringComparison.Ordinal) ? "Hub" : "Controller";
                return true;
            }
        }

        kind = string.Empty;
        return false;
    }
}

/// <summary>
///     Finds internal interfaces and base classes with the most internal implementations or subclasses.
/// </summary>
public sealed class KeyAbstractionsQuery : ICodeGraphQuery
{
    public const string QueryId = "key-abstractions";

    public string Id => QueryId;
    public string Name => "Key abstractions";
    public string Category => "Explore";
    public string Description => "Internal interfaces and base classes with the most implementations or subclasses.";
    public string? DetailsHeader => "Subtypes";

    public CodeQueryResult Execute(CodeQueryContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Graph);

        var graph = context.Graph;
        var subtypesByTarget = new Dictionary<string, HashSet<string>>();

        foreach (var rel in graph.GetAllRelationships())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (rel.Type is not (RelationshipType.Implements or RelationshipType.Inherits))
            {
                continue;
            }

            var sourceType = QueryHelpers.ContainingType(graph, rel.SourceId);
            var targetType = QueryHelpers.ContainingType(graph, rel.TargetId);
            if (sourceType == null || targetType == null || sourceType.Id == targetType.Id)
            {
                continue;
            }

            if (sourceType.IsExternal || targetType.IsExternal)
            {
                continue;
            }

            if (rel.Type == RelationshipType.Implements && targetType.ElementType != CodeElementType.Interface)
            {
                continue;
            }

            if (rel.Type == RelationshipType.Inherits && targetType.ElementType != CodeElementType.Class)
            {
                continue;
            }

            if (!subtypesByTarget.TryGetValue(targetType.Id, out var sources))
            {
                sources = [];
                subtypesByTarget[targetType.Id] = sources;
            }

            sources.Add(sourceType.Id);
        }

        var matches = new List<CodeQueryMatch>(subtypesByTarget.Count);
        foreach (var (targetId, sources) in subtypesByTarget)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var target = graph.TryGetCodeElement(targetId);
            if (target == null || sources.Count == 0)
            {
                continue;
            }

            var count = sources.Count;
            var noun = target.ElementType == CodeElementType.Interface
                ? (count == 1 ? "implementation" : "implementations")
                : (count == 1 ? "subclass" : "subclasses");

            var details = string.Create(CultureInfo.InvariantCulture, $"{count} {noun}");
            matches.Add(new CodeQueryMatch(target, details, count));
        }

        matches.Sort((a, b) =>
        {
            var cmp = b.SortValue.CompareTo(a.SortValue);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Element.FullName, b.Element.FullName);
        });

        return new CodeQueryResult(matches);
    }
}

/// <summary>
///     Ranks internal types by normalized PageRank centrality in the type-level dependency graph.
/// </summary>
public sealed class MostCentralTypesQuery : ICodeGraphQuery
{
    public const string QueryId = "most-central-types";

    public string Id => QueryId;
    public string Name => "Most central types (PageRank)";
    public string Category => "Architecture";
    public string Description => "Internal types ranked by transitive importance (normalized PageRank score, 1.0 = average).";
    public string? DetailsHeader => "Centrality";

    public CodeQueryResult Execute(CodeQueryContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Graph);

        cancellationToken.ThrowIfCancellationRequested();
        var ranked = TypeDependencyAnalysis.Calculate(context.Graph);

        var matches = new List<CodeQueryMatch>(ranked.Count);
        foreach (var info in ranked)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (info.FanIn == 0 && info.FanOut == 0)
            {
                continue;
            }

            var details = string.Create(
                CultureInfo.InvariantCulture,
                $"Score {info.Score:0.00} (In {info.FanIn} · Out {info.FanOut})");
            matches.Add(new CodeQueryMatch(info.Type, details, info.Score));
        }

        return new CodeQueryResult(matches);
    }
}

/// <summary>
///     Ranks internal types by transitive change impact (blast radius).
/// </summary>
public sealed class HighestBlastRadiusQuery : ICodeGraphQuery
{
    public const string QueryId = "highest-blast-radius";

    public string Id => QueryId;
    public string Name => "Highest blast radius";
    public string Category => "Architecture";
    public string Description => "Internal types ranked by how many other types transitively depend on them.";
    public string? DetailsHeader => "Blast Radius";

    public CodeQueryResult Execute(CodeQueryContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Graph);

        cancellationToken.ThrowIfCancellationRequested();
        var ranked = TypeDependencyAnalysis.Calculate(context.Graph);

        var matches = ranked
            .Where(info => info.BlastRadius > 0)
            .OrderByDescending(info => info.BlastRadius)
            .ThenByDescending(info => info.FanIn)
            .ThenBy(info => info.Type.FullName, StringComparer.Ordinal)
            .Select(info =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var noun = info.BlastRadius == 1 ? "type" : "types";
                var details = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{info.BlastRadius} {noun} (In {info.FanIn})");
                return new CodeQueryMatch(info.Type, details, info.BlastRadius);
            })
            .ToList();

        return new CodeQueryResult(matches);
    }
}

/// <summary>
///     Ranks internal types by incoming type-level dependencies (fan-in / hubs).
/// </summary>
public sealed class HighFanInTypesQuery : ICodeGraphQuery
{
    public const string QueryId = "high-fan-in";

    public string Id => QueryId;
    public string Name => "Most depended-on types (Fan-In)";
    public string Category => "Architecture";
    public string Description => "Internal types with the highest number of direct incoming type dependencies.";
    public string? DetailsHeader => "Fan-In";

    public CodeQueryResult Execute(CodeQueryContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Graph);

        cancellationToken.ThrowIfCancellationRequested();
        var typeGraph = TypeGraph.Build(context.Graph);

        var rows = new List<(CodeElement Type, int FanIn, int FanOut)>();
        foreach (var id in typeGraph.Vertices)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var fanIn = typeGraph.In[id].Count;
            if (fanIn == 0)
            {
                continue;
            }

            var type = context.Graph.TryGetCodeElement(id);
            if (type != null)
            {
                rows.Add((type, fanIn, typeGraph.Out[id].Count));
            }
        }

        rows.Sort((a, b) =>
        {
            var cmp = b.FanIn.CompareTo(a.FanIn);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = a.FanOut.CompareTo(b.FanOut);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Type.FullName, b.Type.FullName);
        });

        var matches = rows
            .Select(r => new CodeQueryMatch(
                r.Type,
                string.Create(CultureInfo.InvariantCulture, $"In {r.FanIn} · Out {r.FanOut}"),
                r.FanIn))
            .ToList();

        return new CodeQueryResult(matches);
    }
}

/// <summary>
///     Ranks internal types by outgoing type-level dependencies (fan-out / orchestrators).
/// </summary>
public sealed class HighFanOutTypesQuery : ICodeGraphQuery
{
    public const string QueryId = "high-fan-out";

    public string Id => QueryId;
    public string Name => "Highest fan-out (Orchestrators)";
    public string Category => "Architecture";
    public string Description => "Internal types that depend on the largest number of other internal types.";
    public string? DetailsHeader => "Fan-Out";

    public CodeQueryResult Execute(CodeQueryContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Graph);

        cancellationToken.ThrowIfCancellationRequested();
        var typeGraph = TypeGraph.Build(context.Graph);

        var rows = new List<(CodeElement Type, int FanOut, int FanIn)>();
        foreach (var id in typeGraph.Vertices)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var fanOut = typeGraph.Out[id].Count;
            if (fanOut == 0)
            {
                continue;
            }

            var type = context.Graph.TryGetCodeElement(id);
            if (type != null)
            {
                rows.Add((type, fanOut, typeGraph.In[id].Count));
            }
        }

        rows.Sort((a, b) =>
        {
            var cmp = b.FanOut.CompareTo(a.FanOut);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = a.FanIn.CompareTo(b.FanIn);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Type.FullName, b.Type.FullName);
        });

        var matches = rows
            .Select(r => new CodeQueryMatch(
                r.Type,
                string.Create(CultureInfo.InvariantCulture, $"Out {r.FanOut} · In {r.FanIn}"),
                r.FanOut))
            .ToList();

        return new CodeQueryResult(matches);
    }
}

/// <summary>
///     Ranks internal types by total lines of code (when metrics are available) or direct member count.
/// </summary>
public sealed class LargestTypesQuery : ICodeGraphQuery
{
    public const string QueryId = "largest-types";

    public string Id => QueryId;
    public string Name => "Largest types";
    public string Category => "Metrics";
    public string Description => "Internal types ranked by code lines (when source metrics are available) or member count.";
    public string? DetailsHeader => "Size";

    public CodeQueryResult Execute(CodeQueryContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Graph);

        var metrics = context.Metrics;
        var rows = new List<(CodeElement Type, int CodeLines, int MemberCount)>();
        var anyLoc = false;

        foreach (var node in context.Graph.Nodes.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!node.IsType() || node.IsExternal || node.IsGenerated)
            {
                continue;
            }

            var (codeLines, memberCount) = MeasureOwnMembers(node, metrics);
            if (codeLines > 0)
            {
                anyLoc = true;
            }

            if (codeLines > 0 || memberCount > 0)
            {
                rows.Add((node, codeLines, memberCount));
            }
        }

        if (anyLoc)
        {
            rows.Sort((a, b) =>
            {
                var cmp = b.CodeLines.CompareTo(a.CodeLines);
                if (cmp != 0)
                {
                    return cmp;
                }

                cmp = b.MemberCount.CompareTo(a.MemberCount);
                return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Type.FullName, b.Type.FullName);
            });

            var matches = rows
                .Where(r => r.CodeLines > 0)
                .Select(r =>
                {
                    var noun = r.MemberCount == 1 ? "member" : "members";
                    var details = string.Create(
                        CultureInfo.InvariantCulture,
                        $"{r.CodeLines} LOC · {r.MemberCount} {noun}");
                    return new CodeQueryMatch(r.Type, details, r.CodeLines);
                })
                .ToList();

            return new CodeQueryResult(matches);
        }

        rows.Sort((a, b) =>
        {
            var cmp = b.MemberCount.CompareTo(a.MemberCount);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Type.FullName, b.Type.FullName);
        });

        var fallbackMatches = rows
            .Select(r =>
            {
                var noun = r.MemberCount == 1 ? "member" : "members";
                var details = string.Create(CultureInfo.InvariantCulture, $"{r.MemberCount} {noun}");
                return new CodeQueryMatch(r.Type, details, r.MemberCount);
            })
            .ToList();

        return new CodeQueryResult(fallbackMatches);
    }

    private static (int CodeLines, int MemberCount) MeasureOwnMembers(CodeElement type, MetricStore? metrics)
    {
        var memberCount = 0;
        var codeLines = 0;

        if (metrics is { IsEmpty: false } && metrics.TryGet(type.Id) is { } ownMetrics)
        {
            codeLines += ownMetrics.CodeLines;
        }

        // Walk direct members and their non-type children (e.g. property -> accessors),
        // stopping at nested types so an outer class does not absorb nested types' LOC.
        var stack = new Stack<CodeElement>();
        foreach (var child in type.Children)
        {
            if (child.IsType() || child.IsGenerated)
            {
                continue;
            }

            memberCount++;
            stack.Push(child);
        }

        if (metrics is { IsEmpty: false })
        {
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                if (metrics.TryGet(current.Id) is { } m)
                {
                    codeLines += m.CodeLines;
                }

                foreach (var child in current.Children)
                {
                    if (!child.IsType() && !child.IsGenerated)
                    {
                        stack.Push(child);
                    }
                }
            }
        }

        return (codeLines, memberCount);
    }
}

/// <summary>
///     Ranks internal members by McCabe cyclomatic complexity using collected source metrics.
/// </summary>
public sealed class ComplexMethodsQuery : ICodeGraphQuery
{
    public const string QueryId = "complex-methods";

    public string Id => QueryId;
    public string Name => "Most complex methods";
    public string Category => "Metrics";
    public string Description => "Methods and accessors ranked by cyclomatic complexity (requires collected source metrics).";
    public string? DetailsHeader => "Complexity";

    public CodeQueryResult Execute(CodeQueryContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Graph);

        if (context.Metrics is null || context.Metrics.IsEmpty)
        {
            return new CodeQueryResult([], "No source metrics available (re-import solution to collect metrics)");
        }

        var rows = new List<(CodeElement Element, MemberMetrics Metrics)>();
        foreach (var (id, m) in context.Metrics.Metrics)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var element = context.Graph.TryGetCodeElement(id);
            if (element == null || element.IsExternal || element.IsGenerated)
            {
                continue;
            }

            rows.Add((element, m));
        }

        rows.Sort((a, b) =>
        {
            var cmp = b.Metrics.CyclomaticComplexity.CompareTo(a.Metrics.CyclomaticComplexity);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = b.Metrics.CodeLines.CompareTo(a.Metrics.CodeLines);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Element.FullName, b.Element.FullName);
        });

        var matches = rows
            .Select(r => new CodeQueryMatch(
                r.Element,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"CC {r.Metrics.CyclomaticComplexity} · {r.Metrics.CodeLines} LOC"),
                r.Metrics.CyclomaticComplexity))
            .ToList();

        return new CodeQueryResult(matches);
    }
}

internal static class QueryHelpers
{
    private const string AttributeSuffix = "Attribute";

    public static List<string> FindMatchingAttributes(CodeElement element, HashSet<string> normalizedNames)
    {
        var matched = new List<string>();
        if (element.Attributes.Count == 0)
        {
            return matched;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in element.Attributes)
        {
            var normalized = StripAttributeSuffix(raw);
            if (normalizedNames.Contains(normalized) && seen.Add(normalized))
            {
                matched.Add(normalized);
            }
        }

        matched.Sort(StringComparer.Ordinal);
        return matched;
    }

    public static string StripAttributeSuffix(string attributeName)
    {
        if (attributeName.Length > AttributeSuffix.Length &&
            attributeName.EndsWith(AttributeSuffix, StringComparison.Ordinal))
        {
            return attributeName[..^AttributeSuffix.Length];
        }

        return attributeName;
    }

    public static CodeElement? ContainingType(Graph.CodeGraph graph, string elementId)
    {
        var current = graph.TryGetCodeElement(elementId);
        while (current is not null && !current.IsType())
        {
            current = current.Parent;
        }

        return current;
    }
}
