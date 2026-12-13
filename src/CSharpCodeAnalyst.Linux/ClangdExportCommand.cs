using CSharpCodeAnalyst.CodeGraph.Export;
using CSharpCodeAnalyst.Importers.Clangd;

namespace CSharpCodeAnalyst.Linux;

/// <summary>
///     <c>-clangd</c>: converts one or more YAML index files written by
///     <c>clangd-indexer --format=yaml</c> into a code graph and writes it in the plain text graph
///     format. Runs the exact same <see cref="ClangdYamlConverter" /> as the Windows application, so
///     multi-hundred-MB YAML files can be filtered down to a compact graph file right on Linux.
/// </summary>
internal sealed class ClangdExportCommand
{
    private readonly ClangdExportOptions _options;
    private readonly TextWriter _output;

    public ClangdExportCommand(ClangdExportOptions options, TextWriter output)
    {
        _options = options;
        _output = output;
    }

    public Task ExecuteAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        _output.WriteLine($"Converting {_options.YamlFiles.Count} clangd YAML file(s) ...");
        var projectName = DoxygenExportCommand.ToPlainTextName(_options.ProjectName);
        if (projectName != _options.ProjectName)
        {
            _output.WriteLine($"The project name '{_options.ProjectName}' contains whitespace, which the graph file cannot carry. Using '{projectName}'.");
        }

        var converter = new ClangdYamlConverter(_options.HierarchyMode, _options.SourceRoot);
        var graph = converter.Convert(_options.YamlFiles, projectName, cancellationToken: cancellationToken);

        var outputDirectory = Path.GetDirectoryName(_options.OutputFile);
        if (!string.IsNullOrEmpty(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
        }

        CodeGraphSerializer.SerializeToFile(graph, _options.OutputFile);

        _output.WriteLine(
            $"Wrote {graph.Nodes.Count} code elements and {graph.GetAllRelationships().Count()} relationships to {_options.OutputFile}");
        if (converter.SkippedExternalSymbols > 0)
        {
            _output.WriteLine($"Filtered out {converter.SkippedExternalSymbols} external symbols outside the source root.");
        }

        if (converter.SkippedUnresolvedReferences > 0)
        {
            _output.WriteLine($"Skipped {converter.SkippedUnresolvedReferences} references or relations outside the graph.");
        }

        return Task.CompletedTask;
    }
}
