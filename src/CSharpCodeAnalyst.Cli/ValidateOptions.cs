namespace CSharpCodeAnalyst.Cli;

/// <summary>
///     Validated options for architectural rule validation.
/// </summary>
internal sealed record ValidateOptions(
    string SolutionFile,
    string RulesFile,
    string? SarifFile,
    string? SourceRoot,
    bool Quiet,
    string? ProjectExcludeFilter,
    bool? IncludeExternalCode,
    string? BuildConfiguration)
{
    private static readonly HashSet<string> KnownKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "validate", // Optional: validation is the default command when omitted.
        "sln",
        "rules",
        "sarif",
        "source-root",
        "quiet",
        "exclude-projects",
        "include-external",
        "configuration",
        "help",
        "?"
    };

    public static bool TryParse(Arguments arguments, out ValidateOptions options, out string problem)
    {
        options = default!;

        foreach (var key in arguments.Keys)
        {
            if (!KnownKeys.Contains(key))
            {
                problem = $"Unknown argument '-{key}'.";
                return false;
            }
        }

        var sln = arguments.Get("sln");
        if (string.IsNullOrWhiteSpace(sln))
        {
            problem = "Missing required argument -sln:<solution_file>.";
            return false;
        }

        var rules = arguments.Get("rules");
        if (string.IsNullOrWhiteSpace(rules))
        {
            problem = "Missing required argument -rules:<rules_file>.";
            return false;
        }

        if (arguments.Has("sarif") && arguments.Get("sarif") is null)
        {
            problem = "Argument -sarif requires a file path (-sarif:<file>).";
            return false;
        }

        if (arguments.Has("source-root") && arguments.Get("source-root") is null)
        {
            problem = "Argument -source-root requires a directory path (-source-root:<dir>).";
            return false;
        }

        if (arguments.Has("configuration") && string.IsNullOrWhiteSpace(arguments.Get("configuration")))
        {
            problem = "Argument -configuration requires a name (-configuration:<name>).";
            return false;
        }

        bool? includeExternal = null;
        if (arguments.Has("include-external"))
        {
            var raw = arguments.Get("include-external");
            if (raw is null)
            {
                includeExternal = true;
            }
            else if (bool.TryParse(raw, out var parsed))
            {
                includeExternal = parsed;
            }
            else
            {
                problem = $"Invalid value '{raw}' for -include-external (expected true or false).";
                return false;
            }
        }

        // Empty -exclude-projects: explicitly clears any filter from appsettings.json.
        string? excludeFilter = arguments.Has("exclude-projects")
            ? arguments.Get("exclude-projects") ?? string.Empty
            : null;

        options = new ValidateOptions(
            SolutionFile: sln,
            RulesFile: rules,
            SarifFile: arguments.Get("sarif"),
            SourceRoot: arguments.Get("source-root"),
            Quiet: arguments.Has("quiet"),
            ProjectExcludeFilter: excludeFilter,
            IncludeExternalCode: includeExternal,
            BuildConfiguration: arguments.Get("configuration"));

        problem = string.Empty;
        return true;
    }
}
