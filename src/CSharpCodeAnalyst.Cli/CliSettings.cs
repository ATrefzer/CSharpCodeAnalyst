using System.Text.Json;

namespace CSharpCodeAnalyst.Cli;

/// <summary>
///     Optional parser defaults read from an <c>appsettings.json</c> sitting next to the CLI
///     executable (e.g. when shipped alongside <c>CSharpCodeAnalyst.exe</c>). Missing the file is
///     normal in standalone / CI setups and simply uses built-in defaults.
/// </summary>
internal sealed record CliSettings(string ProjectExcludeFilter, bool IncludeExternalCode, string? BuildConfiguration = null)
{
    public static CliSettings Default { get; } = new(string.Empty, false);

    public static CliSettings Load(string? baseDirectory = null)
    {
        var directory = baseDirectory ?? AppContext.BaseDirectory;
        var path = Path.Combine(directory, "appsettings.json");
        if (!File.Exists(path))
        {
            return Default;
        }

        try
        {
            using var stream = File.OpenRead(path);
            using var doc = JsonDocument.Parse(stream);
            if (!doc.RootElement.TryGetProperty("ApplicationSettings", out var section) ||
                section.ValueKind != JsonValueKind.Object)
            {
                return Default;
            }

            var excludeFilter = string.Empty;
            if (section.TryGetProperty("DefaultProjectExcludeFilter", out var filterElement) &&
                filterElement.ValueKind == JsonValueKind.String)
            {
                excludeFilter = CleanupProjectFilters(filterElement.GetString() ?? string.Empty);
            }

            var includeExternal = false;
            if (section.TryGetProperty("IncludeExternalCode", out var externalElement) &&
                externalElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                includeExternal = externalElement.GetBoolean();
            }

            string? buildConfiguration = null;
            if (section.TryGetProperty("BuildConfiguration", out var configurationElement) &&
                configurationElement.ValueKind == JsonValueKind.String)
            {
                buildConfiguration = configurationElement.GetString();
            }

            return new CliSettings(excludeFilter, includeExternal, buildConfiguration);
        }
        catch (Exception)
        {
            return Default;
        }
    }

    public static string CleanupProjectFilters(string filterText)
    {
        char[] separators = [';', '\n', '\r'];
        var parts = filterText
            .Split(separators, StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e.Trim())
            .Where(f => !string.IsNullOrWhiteSpace(f));
        return string.Join(";", parts);
    }
}
