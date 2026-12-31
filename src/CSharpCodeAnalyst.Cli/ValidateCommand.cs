using System.Diagnostics;
using System.Reflection;
using System.Text;
using CSharpCodeAnalyst.ArchitecturalRules;
using CSharpCodeAnalyst.ArchitecturalRules.Sarif;
using CSharpCodeAnalyst.CodeGraph.Metrics;
using CSharpCodeAnalyst.CodeParser.Parser;
using CSharpCodeAnalyst.CodeParser.Parser.Config;

namespace CSharpCodeAnalyst.Cli;

internal delegate Task<SolutionParseOutput> SolutionParseDelegate(string solutionPath, CliSettings settings);

internal sealed record SolutionParseOutput(
    CodeGraph.Graph.CodeGraph Graph,
    MetricStore Metrics,
    bool HasFailures,
    string FailuresText,
    string WarningsText);

/// <summary>
///     Validates a C# solution against an architectural rules file.
///     Follows standard CLI stream separation: the readable report goes to <c>stdout</c>, while
///     progress, diagnostics, warnings, and errors go to <c>stderr</c>.
/// </summary>
internal sealed class ValidateCommand
{
    private const string ParserFailuresWarning =
        "Parser reported failures for one or more projects; the analyzed graph may be incomplete. See the failures listed above.";

    private readonly ValidateOptions _options;
    private readonly TextWriter _output;
    private readonly TextWriter _error;
    private readonly SolutionParseDelegate _parseSolution;
    private readonly string _settingsDirectory;

    public ValidateCommand(
        ValidateOptions options,
        TextWriter output,
        TextWriter error,
        SolutionParseDelegate? parseSolution = null,
        string? settingsDirectory = null)
    {
        _options = options;
        _output = output;
        _error = error;
        _parseSolution = parseSolution ?? ParseSolutionWithRoslynAsync;
        _settingsDirectory = settingsDirectory ?? AppContext.BaseDirectory;
    }

    public async Task<int> ExecuteAsync()
    {
        WriteInfo("Verify architectural rules.");
        WriteInfo($"Solution file: {_options.SolutionFile}");
        WriteInfo($"Rules file: {_options.RulesFile}");

        if (!File.Exists(_options.SolutionFile))
        {
            _error.WriteLine("Solution file not found.");
            return CommandLine.Failure;
        }

        if (!File.Exists(_options.RulesFile))
        {
            _error.WriteLine("Rules file not found.");
            return CommandLine.Failure;
        }

        // Parse the rules file first so a syntax error fails fast before spending seconds in Roslyn.
        var rulesText = await File.ReadAllTextAsync(_options.RulesFile).ConfigureAwait(false);
        var rules = RuleParser.ParseRules(rulesText);

        var settings = ResolveSettings();

        SolutionParseOutput parsed;
        using (CaptureTrace())
        {
            parsed = await _parseSolution(_options.SolutionFile, settings).ConfigureAwait(false);
        }

        if (!string.IsNullOrEmpty(parsed.FailuresText))
        {
            _error.WriteLine("Parser failures:");
            _error.WriteLine(parsed.FailuresText);
        }

        if (!string.IsNullOrEmpty(parsed.WarningsText))
        {
            WriteInfo("Parser warnings:");
            WriteInfo(parsed.WarningsText);
        }

        if (parsed.HasFailures)
        {
            _error.WriteLine($"Warning: {ParserFailuresWarning}");
        }

        var analysisResult = RuleEngine.Execute(rules, parsed.Graph, parsed.Metrics);
        var formatted = ViolationsFormatter.Format(parsed.Graph, analysisResult);

        // Report goes cleanly to stdout so "> result.txt" or "| tee result.txt" captures only the report.
        _output.WriteLine(formatted);

        await WriteSarifAsync(parsed.Graph, analysisResult, parsed.HasFailures).ConfigureAwait(false);

        var exitCode = analysisResult.Violations.Count == 0
            ? CommandLine.Success
            : CommandLine.ViolationsFound;
        WriteInfo($"Analysis complete. Result code: {exitCode}");
        return exitCode;
    }

    private void WriteInfo(string message)
    {
        if (!_options.Quiet)
        {
            _error.WriteLine(message);
        }
    }

    private CliSettings ResolveSettings()
    {
        var baseSettings = CliSettings.Load(_settingsDirectory);
        var excludeFilter = _options.ProjectExcludeFilter is not null
            ? CliSettings.CleanupProjectFilters(_options.ProjectExcludeFilter)
            : baseSettings.ProjectExcludeFilter;
        var includeExternal = _options.IncludeExternalCode ?? baseSettings.IncludeExternalCode;
        var buildConfiguration = _options.BuildConfiguration ?? baseSettings.BuildConfiguration;
        return new CliSettings(excludeFilter, includeExternal, buildConfiguration);
    }

    private async Task WriteSarifAsync(
        CodeGraph.Graph.CodeGraph graph,
        RuleAnalysisResult analysisResult,
        bool hasParserFailures)
    {
        if (string.IsNullOrEmpty(_options.SarifFile))
        {
            return;
        }

        var sourceRoot = string.IsNullOrEmpty(_options.SourceRoot)
            ? Path.GetDirectoryName(Path.GetFullPath(_options.SolutionFile))
            : _options.SourceRoot;

        var context = new SarifContext
        {
            SourceRoot = sourceRoot,
            RulesFile = _options.RulesFile,
            ToolVersion = GetToolVersion(),
            RunNotifications = hasParserFailures ? [ParserFailuresWarning] : []
        };

        var sarif = SarifFormatter.Format(graph, analysisResult, context);
        EnsureDirectoryExists(_options.SarifFile);
        await File.WriteAllTextAsync(_options.SarifFile, sarif, new UTF8Encoding(false)).ConfigureAwait(false);

        WriteInfo($"SARIF report written to: {_options.SarifFile}");
    }

    private static async Task<SolutionParseOutput> ParseSolutionWithRoslynAsync(string solutionPath, CliSettings settings)
    {
        Initializer.InitializeMsBuildLocator();

        var filter = new ProjectExclusionRegExCollection();
        filter.Initialize(settings.ProjectExcludeFilter);
        var parser = new Parser(new ParserConfig(filter, settings.IncludeExternalCode,
            buildConfiguration: settings.BuildConfiguration));
        var parseResult = await parser.ParseAsync(solutionPath).ConfigureAwait(false);

        return new SolutionParseOutput(
            parseResult.CodeGraph,
            parseResult.Metrics,
            parser.Diagnostics.Failures.Count > 0,
            parser.Diagnostics.FormatFailures(),
            parser.Diagnostics.FormatWarnings());
    }

    private static string GetToolVersion()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        return string.IsNullOrEmpty(informational)
            ? assembly.GetName().Version?.ToString() ?? "0.0.0"
            : informational;
    }

    internal static void EnsureDirectoryExists(string filePath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    private IDisposable CaptureTrace()
    {
        var listener = new InfoTraceListener(this);
        Trace.Listeners.Add(listener);
        return new TraceRegistration(listener);
    }

    private sealed class InfoTraceListener(ValidateCommand owner) : TraceListener
    {
        public override void Write(string? message)
        {
            if (!string.IsNullOrEmpty(message) && !owner._options.Quiet)
            {
                owner._error.Write(message);
            }
        }

        public override void WriteLine(string? message)
        {
            if (message is not null)
            {
                owner.WriteInfo(message);
            }
        }
    }

    private sealed class TraceRegistration(TraceListener listener) : IDisposable
    {
        public void Dispose()
        {
            Trace.Listeners.Remove(listener);
            listener.Dispose();
        }
    }
}
