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
///     Validates a C# solution against an architectural rules file and writes text and/or SARIF output.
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
        using var log = LogSink.Create(_output, _error, _options.Quiet, _options.LogFile);

        log.WriteInfo("Verify architectural rules.");
        log.WriteInfo($"Solution file: {_options.SolutionFile}");
        log.WriteInfo($"Rules file: {_options.RulesFile}");

        if (!File.Exists(_options.SolutionFile))
        {
            log.WriteError("Solution file not found.");
            return CommandLine.Failure;
        }

        if (!File.Exists(_options.RulesFile))
        {
            log.WriteError("Rules file not found.");
            return CommandLine.Failure;
        }

        // Parse the rules file first so a syntax error fails fast before spending seconds in Roslyn.
        var rulesText = await File.ReadAllTextAsync(_options.RulesFile).ConfigureAwait(false);
        var rules = RuleParser.ParseRules(rulesText);

        var settings = ResolveSettings();

        SolutionParseOutput parsed;
        using (log.CaptureTrace())
        {
            parsed = await _parseSolution(_options.SolutionFile, settings).ConfigureAwait(false);
        }

        if (!string.IsNullOrEmpty(parsed.FailuresText))
        {
            log.WriteError("Parser failures:");
            log.WriteError(parsed.FailuresText);
        }

        if (!string.IsNullOrEmpty(parsed.WarningsText))
        {
            log.WriteInfo("Parser warnings:");
            log.WriteInfo(parsed.WarningsText);
        }

        if (parsed.HasFailures)
        {
            log.WriteInfo($"Warning: {ParserFailuresWarning}");
        }

        var analysisResult = RuleEngine.Execute(rules, parsed.Graph, parsed.Metrics);
        var formatted = ViolationsFormatter.Format(parsed.Graph, analysisResult);

        if (!string.IsNullOrEmpty(_options.OutFile))
        {
            EnsureDirectoryExists(_options.OutFile);
            await File.WriteAllTextAsync(_options.OutFile, formatted, Encoding.UTF8).ConfigureAwait(false);
        }

        log.WriteLine(formatted);

        await WriteSarifAsync(parsed.Graph, analysisResult, parsed.HasFailures, log).ConfigureAwait(false);

        var exitCode = analysisResult.Violations.Count == 0
            ? CommandLine.Success
            : CommandLine.ViolationsFound;
        log.WriteInfo($"Analysis complete. Result code: {exitCode}");
        return exitCode;
    }

    private CliSettings ResolveSettings()
    {
        var baseSettings = CliSettings.Load(_settingsDirectory);
        var excludeFilter = _options.ProjectExcludeFilter is not null
            ? CliSettings.CleanupProjectFilters(_options.ProjectExcludeFilter)
            : baseSettings.ProjectExcludeFilter;
        var includeExternal = _options.IncludeExternalCode ?? baseSettings.IncludeExternalCode;
        return new CliSettings(excludeFilter, includeExternal);
    }

    private async Task WriteSarifAsync(
        CodeGraph.Graph.CodeGraph graph,
        RuleAnalysisResult analysisResult,
        bool hasParserFailures,
        LogSink log)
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

        log.WriteInfo($"SARIF report written to: {_options.SarifFile}");
    }

    private static async Task<SolutionParseOutput> ParseSolutionWithRoslynAsync(string solutionPath, CliSettings settings)
    {
        Initializer.InitializeMsBuildLocator();

        var filter = new ProjectExclusionRegExCollection();
        filter.Initialize(settings.ProjectExcludeFilter);
        var parser = new Parser(new ParserConfig(filter, settings.IncludeExternalCode));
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

    /// <summary>
    ///     Mirrors output to stdout/stderr (unless quiet) and an optional log file, and temporarily
    ///     forwards <see cref="Trace" /> messages emitted by <c>CodeParser</c>.
    /// </summary>
    private sealed class LogSink : IDisposable
    {
        private readonly TextWriter _output;
        private readonly TextWriter _error;
        private readonly bool _quiet;
        private readonly StreamWriter? _fileWriter;

        private LogSink(TextWriter output, TextWriter error, bool quiet, StreamWriter? fileWriter)
        {
            _output = output;
            _error = error;
            _quiet = quiet;
            _fileWriter = fileWriter;
        }

        public static LogSink Create(TextWriter output, TextWriter error, bool quiet, string? logFile)
        {
            StreamWriter? fileWriter = null;
            if (!string.IsNullOrEmpty(logFile))
            {
                try
                {
                    EnsureDirectoryExists(logFile);
                    fileWriter = new StreamWriter(logFile, append: false, Encoding.UTF8) { AutoFlush = true };
                }
                catch (Exception ex)
                {
                    // Losing the log file must not abort a validation that would otherwise run.
                    error.WriteLine($"Warning: Could not open log file '{logFile}': {ex.Message}");
                }
            }

            return new LogSink(output, error, quiet, fileWriter);
        }

        public void WriteInfo(string message) => WriteLine(message);

        public void WriteLine(string message)
        {
            if (!_quiet)
            {
                _output.WriteLine(message);
            }

            _fileWriter?.WriteLine(message);
        }

        public void WriteError(string message)
        {
            _error.WriteLine(message);
            _fileWriter?.WriteLine(message);
        }

        public IDisposable CaptureTrace()
        {
            var listener = new SinkTraceListener(this);
            Trace.Listeners.Add(listener);
            return new TraceRegistration(listener);
        }

        public void Dispose()
        {
            _fileWriter?.Dispose();
        }

        private sealed class SinkTraceListener(LogSink sink) : TraceListener
        {
            public override void Write(string? message)
            {
                if (!string.IsNullOrEmpty(message))
                {
                    sink.WriteLine(message);
                }
            }

            public override void WriteLine(string? message)
            {
                if (message is not null)
                {
                    sink.WriteLine(message);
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
}
