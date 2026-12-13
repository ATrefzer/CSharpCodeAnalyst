using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.CodeGraph.Metrics;

namespace CSharpCodeAnalyst.CodeGraph.Queries;

/// <summary>
///     Inputs passed to an <see cref="ICodeGraphQuery" />. Bundled in a context object so future
///     queries (e.g. git history, external contracts, or parsed query expressions) can receive
///     additional data without breaking existing query implementations.
/// </summary>
public sealed record CodeQueryContext(
    Graph.CodeGraph Graph,
    MetricStore? Metrics = null);

/// <summary>
///     One matched element produced by an <see cref="ICodeGraphQuery" />, together with a short
///     human-readable explanation/metric string and a numeric sort key.
/// </summary>
public sealed record CodeQueryMatch(
    CodeElement Element,
    string Details = "",
    double SortValue = 0);

/// <summary>
///     Output of executing an <see cref="ICodeGraphQuery" />: the ranked matches plus an optional
///     user-facing notice (for example when source metrics were not collected).
/// </summary>
public sealed record CodeQueryResult(
    IReadOnlyList<CodeQueryMatch> Matches,
    string? Notice = null);

/// <summary>
///     A named, read-only query over a <see cref="Graph.CodeGraph" />. Built-in presets and future
///     user-authored or DSL-parsed queries share this contract so the UI stays agnostic of how a
///     query selects and ranks elements.
/// </summary>
public interface ICodeGraphQuery
{
    /// <summary>Stable identifier used for caching and programmatic lookup.</summary>
    string Id { get; }

    /// <summary>Display name shown in the query selector.</summary>
    string Name { get; }

    /// <summary>Optional grouping label in the query selector (empty string for ungrouped defaults).</summary>
    string Category { get; }

    /// <summary>Concise tooltip explaining what the query finds and how results are ranked.</summary>
    string Description { get; }

    /// <summary>
    ///     Column header for <see cref="CodeQueryMatch.Details" /> when this query is active, or
    ///     <c>null</c> if the query produces no extra detail column (e.g. "All elements").
    /// </summary>
    string? DetailsHeader { get; }

    CodeQueryResult Execute(CodeQueryContext context, CancellationToken cancellationToken = default);
}
