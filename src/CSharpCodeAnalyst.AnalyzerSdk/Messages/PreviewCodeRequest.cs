using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.AnalyzerSdk.Messages;

/// <summary>
///     Requests opening (or updating) the floating code preview window for one or more source locations.
/// </summary>
public sealed record PreviewCodeRequest(
    string Title,
    IReadOnlyList<SourceLocation> Locations,
    int InitialIndex = 0);
