using System.Windows;
using CSharpCodeAnalyst.CodeGraph.Contracts;
using CSharpCodeAnalyst.CodeGraph.Metrics;
using CSharpCodeAnalyst.Importers.Contracts;
using CSharpCodeAnalyst.Importers.Resources;

namespace CSharpCodeAnalyst.Importers.Clangd;

/// <summary>
///     Imports one or more YAML index files produced by <c>clangd-indexer --format=yaml</c>.
///     Like the jdeps importer, this does not run any external tool itself - the user generates the
///     YAML index from their <c>compile_commands.json</c> (on Windows or Linux) and selects it here.
/// </summary>
public sealed class ClangdImporter : IImporter
{
    public string Id
    {
        get => "clangd";
    }

    public string Name
    {
        get => Strings.ImportClangd_Label;
    }

    public string Description
    {
        get => Strings.ImportClangd_Description;
    }

    public bool IsAvailable(out string? unavailableReason)
    {
        // Reading YAML files needs no external tool.
        unavailableReason = null;
        return true;
    }

    public async Task<ParseResult?> ImportAsync(IImportContext context)
    {
        var viewModel = new ClangdImportDialogViewModel();
        var dialog = new ClangdImportDialog(viewModel, context.UserNotification) { Owner = Application.Current.MainWindow };
        if (dialog.ShowDialog() != true)
        {
            return null;
        }

        var yamlFiles = viewModel.GetYamlFiles();
        var projectName = viewModel.ProjectName.Trim();
        var sourceRoot = string.IsNullOrWhiteSpace(viewModel.SourceRoot) ? null : viewModel.SourceRoot.Trim();
        var hierarchyMode = viewModel.SelectedHierarchyMode.Value;

        return await Task.Run(() =>
        {
            context.Progress.Report(Strings.ImportClangd_Converting);
            var converter = new ClangdYamlConverter(hierarchyMode, sourceRoot);
            var graph = converter.Convert(yamlFiles, projectName, context.Progress, context.CancellationToken);

            // clangd-indexer reports no source metrics.
            return (ParseResult?)new ParseResult(graph, new MetricStore());
        }, context.CancellationToken);
    }
}
