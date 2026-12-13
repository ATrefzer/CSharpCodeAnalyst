using System.Diagnostics.CodeAnalysis;
using CSharpCodeAnalyst.Importers.Clangd;

namespace CSharpCodeAnalyst.Linux;

/// <summary>
///     What <c>-clangd</c> was asked to do. Mirrors the Windows clangd import dialog so a graph
///     written on Linux matches one converted interactively on Windows.
/// </summary>
internal sealed record ClangdExportOptions(
    IReadOnlyList<string> YamlFiles,
    string OutputFile,
    string? SourceRoot,
    ClangdHierarchyMode HierarchyMode,
    string ProjectName)
{
    private static readonly HashSet<string> KnownKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "clangd", "yaml", "out", "source", "hierarchy", "name"
    };

    public static bool TryParse(Arguments arguments, [NotNullWhen(true)] out ClangdExportOptions? options,
        [NotNullWhen(false)] out string? problem)
    {
        options = null;

        var unknown = arguments.Keys.Where(key => !KnownKeys.Contains(key)).ToList();
        if (unknown.Count > 0)
        {
            problem = $"Unknown argument(s): {string.Join(", ", unknown.Select(key => "-" + key))}.";
            return false;
        }

        var rawYamls = arguments.GetAll("yaml");
        if (rawYamls.Count == 0)
        {
            problem = "-yaml:<file> is required.";
            return false;
        }

        var yamlFiles = new List<string>();
        foreach (var rawYaml in rawYamls)
        {
            var fullPath = Path.GetFullPath(rawYaml);
            if (!File.Exists(fullPath))
            {
                problem = $"The YAML file '{fullPath}' does not exist.";
                return false;
            }

            yamlFiles.Add(fullPath);
        }

        var output = arguments.Get("out");
        if (output is null)
        {
            problem = "-out:<file> is required.";
            return false;
        }

        var hierarchy = ClangdHierarchyMode.Declared;
        var hierarchyText = arguments.Get("hierarchy");
        if (hierarchyText is not null && !Enum.TryParse(hierarchyText, true, out hierarchy))
        {
            problem = $"Unknown hierarchy '{hierarchyText}'. Use declared or directories.";
            return false;
        }

        var sourceRoot = arguments.Get("source")?.Trim();
        if (string.IsNullOrEmpty(sourceRoot))
        {
            sourceRoot = null;
        }

        if (hierarchy == ClangdHierarchyMode.Directories && sourceRoot is null)
        {
            problem = "-source:<prefix> is required when -hierarchy:directories is used.";
            return false;
        }

        var name = arguments.Get("name")?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            name = DeriveProjectName(sourceRoot, yamlFiles[0]);
        }

        if (string.IsNullOrEmpty(name))
        {
            problem = "Cannot derive a project name. Pass -name:<name>.";
            return false;
        }

        options = new ClangdExportOptions(yamlFiles, Path.GetFullPath(output), sourceRoot, hierarchy, name);
        problem = null;
        return true;
    }

    private static string DeriveProjectName(string? sourceRoot, string firstYamlFile)
    {
        if (sourceRoot is not null)
        {
            var normalized = ClangdYamlConverter.NormalizeRootPrefix(sourceRoot);
            if (!string.IsNullOrEmpty(normalized))
            {
                var lastSlash = normalized.LastIndexOf('/');
                var segment = lastSlash >= 0 ? normalized[(lastSlash + 1)..] : normalized;
                if (!string.IsNullOrEmpty(segment))
                {
                    return segment;
                }
            }
        }

        return Path.GetFileNameWithoutExtension(firstYamlFile);
    }
}
