using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using CSharpCodeAnalyst.Analyzers.ArchitecturalRules.Presentation;
using CSharpCodeAnalyst.Analyzers.ArchitecturalRules.Rules;
using CSharpCodeAnalyst.Analyzers.Resources;
using CSharpCodeAnalyst.AnalyzerSdk.Contracts;
using CSharpCodeAnalyst.AnalyzerSdk.Messages;
using CSharpCodeAnalyst.AnalyzerSdk.Notifications;
using CSharpCodeAnalyst.CodeGraph.Metrics;

namespace CSharpCodeAnalyst.Analyzers.ArchitecturalRules;

public class Analyzer : IAnalyzer
{
    private readonly IPublisher _messaging;

    /// <summary>Per-element source metrics, needed by the code element metric rules. May be empty.</summary>
    private readonly MetricStore _metricStore;

    private readonly IUserNotification _userNotification;
    private CodeGraph.Graph.CodeGraph? _currentGraph;
    private bool _isDirty;
    private ArchitecturalRulesDialog? _openDialog;
    private List<RuleBase> _rules = [];

    // Stays empty until the user validates or a saved project is loaded. The sample rules are
    // only a dialog placeholder and must never be persisted as if the user had written them.
    private string _rulesText = string.Empty;

    // Violations of the last validation run - the source for "Accept Baseline".
    private List<Violation> _lastViolations = [];

    public Analyzer(IPublisher messaging, IUserNotification userNotification, MetricStore metricStore)
    {
        _messaging = messaging;
        _userNotification = userNotification;
        _metricStore = metricStore;

        // Subscribe to application exit event to close the dialog. This is a UI-only concern and
        // must only be touched from the thread that owns the Application. The CLI validation path
        // constructs the analyzer on a worker thread (after an awaited parse), where accessing
        // Application.Exit would throw (Dispatcher VerifyAccess) - so guard on thread access too.
        if (Application.Current is { } app && app.CheckAccess())
        {
            app.Exit += OnApplicationExit;
        }
    }

    public void Analyze(CodeGraph.Graph.CodeGraph graph)
    {
        // If dialog is already open, just bring it to front
        if (_openDialog != null)
        {
            _openDialog.Activate();
            return;
        }

        _currentGraph = graph;

        _openDialog = new ArchitecturalRulesDialog
        {
            // If we omit the owner, the dialog may appear behind the main window
            // However, it would be automatically closed when the main window closes.
            Owner = Application.Current.MainWindow,

            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            // Load existing rules or provide sample rules
            RulesText = string.IsNullOrEmpty(_rulesText) ? GetSampleRules() : _rulesText,
            UserNotification = _userNotification
        };

        // Set up validation callback
        _openDialog.OnValidateRequested = OnValidateRules;
        _openDialog.OnAcceptBaselineRequested = OnAcceptBaseline;
        _openDialog.OnRemoveUnusedRulesRequested = OnRemoveUnusedRules;
        _openDialog.OnGenerateRulesRequested = OnGenerateRules;

        // Handle dialog closing
        _openDialog.Closed += (_, _) =>
        {
            _openDialog = null;
            _currentGraph = null;
            _lastViolations = [];
        };

        _openDialog.Show();
    }

    public string Name
    {
        get => Strings.Analyzer_ArchitecturalRules_Label;
    }

    public string Description { get; } = Strings.Analyzer_ArchitecturalRules_Tooltip;

    public string Id
    {
        get => "ArchitecturalRules";
    }

    public string? GetPersistentData()
    {
        SetDirty(false);

        if (string.IsNullOrEmpty(_rulesText))
        {
            return null;
        }

        var persistentData = new PersistenceData
        {
            RulesText = _rulesText
        };

        return JsonSerializer.Serialize(persistentData);
    }

    public void SetPersistentData(string? data)
    {
        if (string.IsNullOrEmpty(data))
        {
            _rulesText = string.Empty;
            _rules.Clear();
            SetDirty(false);
            return;
        }

        try
        {
            var persistentData = JsonSerializer.Deserialize<PersistenceData>(data);
            if (persistentData != null)
            {
                // Set directly instead of going through ParseAndStoreRules: loading a saved
                // project is not a user edit and must not mark the analyzer dirty.
                _rulesText = persistentData.RulesText ?? string.Empty;
                _rules = RuleParser.ParseRules(_rulesText);
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine(ex);

            // If deserialization fails, reset to empty
            _rulesText = string.Empty;
            _rules.Clear();
        }

        SetDirty(false);
    }

    public bool IsDirty()
    {
        return _isDirty;
    }

    public event EventHandler? DataChanged;

    private void OnValidateRules(string rulesText)
    {
        if (_currentGraph == null)
        {
            return;
        }

        try
        {
            ParseAndStoreRules(rulesText);
        }
        catch (Exception ex)
        {
            _userNotification.ShowError(string.Format(Strings.Analyzer_ArchitecturalRules_ParseError, ex.Message));
            return;
        }

        var result = RuleEngine.Execute(_rules, _currentGraph, _metricStore);

        // Remember the violations so the user can freeze them as a baseline.
        _lastViolations = result.Violations;

        UpdateDialog(result);
        ShowViolations(result, _currentGraph);
    }

    /// <summary>
    ///     The result table lives behind the modeless dialog, so every outcome also gets an inline
    ///     status line - otherwise validating looks like it did nothing when only violations changed.
    ///     Warnings and a clean run additionally raise a notification.
    /// </summary>
    private void UpdateDialog(RuleAnalysisResult result)
    {
        string status;
        if (result.Warnings.Count > 0)
        {
            _userNotification.ShowErrorWarningDialog([], result.Warnings);
            status = string.Format(Strings.Rules_Status_Warnings, result.Warnings.Count, result.Violations.Count);
        }
        else if (result.Violations.Count > 0)
        {
            status = string.Format(Strings.Rules_Status_Violations, result.Violations.Count);
        }
        else
        {
            _userNotification.ShowSuccess(Strings.Analyzer_ArchitecturalRules_NoData);
            status = Strings.Rules_Status_Clean;
        }

        if (_openDialog is null)
        {
            return;
        }

        _openDialog.HasViolations = result.Violations.Count > 0;
        _openDialog.StatusText = status;
    }

    private void ShowViolations(RuleAnalysisResult result, CodeGraph.Graph.CodeGraph graph)
    {
        var violationsViewModel = new RuleViolationsViewModel(result.Violations, graph, _messaging);
        _messaging.Publish(new ShowTabularDataRequest(Id, Name, violationsViewModel));
    }

    /// <summary>
    ///     Freezes the violations of the last validation: dependency violations become ALLOW
    ///     exceptions appended to the rules, system metric rules get their threshold relaxed in place.
    ///     Afterwards the rules are re-validated so the user sees the now-clean state.
    /// </summary>
    private void OnAcceptBaseline()
    {
        if (_currentGraph == null || _openDialog == null || _lastViolations.Count == 0)
        {
            return;
        }

        // A violated system metric rule is relaxed in place, the remaining violations become ALLOW lines.
        var relaxed = BaselineGenerator.RelaxSystemMetricRules(_openDialog.RulesText, _lastViolations);
        var allowRules = BaselineGenerator.GenerateAllowRules(relaxed, _lastViolations, _currentGraph);

        var nothingToFreeze = string.IsNullOrEmpty(allowRules) && relaxed == _openDialog.RulesText;
        if (nothingToFreeze)
        {
            return;
        }

        var newText = string.IsNullOrEmpty(allowRules) ? relaxed : Append(relaxed, allowRules);

        _openDialog.RulesText = newText;

        // Re-validate so the result table and the button state reflect the new baseline.
        OnValidateRules(newText);
    }

    /// <summary>Appends the generated rules below a dated header comment.</summary>
    private static string Append(string rulesText, string generatedRules)
    {
        var newLine = Environment.NewLine;
        var header = string.Format(Strings.ArchitecturalRules_Baseline_Header, DateTime.Now);

        return $"{rulesText.TrimEnd()}{newLine}{newLine}// {header}{newLine}{generatedRules.TrimEnd()}{newLine}";
    }

    /// <summary>
    ///     Removes rules that currently match no code element (behaviour-preserving) and re-validates.
    /// </summary>
    private void OnRemoveUnusedRules()
    {
        if (_currentGraph == null || _openDialog == null)
        {
            return;
        }

        var (cleaned, removed) = RuleCleaner.RemoveUnusedRules(_openDialog.RulesText, _currentGraph);
        if (removed == 0)
        {
            _userNotification.ShowSuccess(Strings.Analyzer_ArchitecturalRules_Cleanup_NothingToRemove);
            return;
        }

        _openDialog.RulesText = cleaned;

        // Re-validate so the result table and button states reflect the cleaned rule set.
        OnValidateRules(cleaned);

        _userNotification.ShowSuccess(string.Format(Strings.Analyzer_ArchitecturalRules_Cleanup_Removed, removed));
    }

    /// <summary>
    ///     Replaces all rules with a generated set that freezes the current assembly-level
    ///     dependency structure, then re-validates. Confirmation is handled in the dialog before invoking.
    /// </summary>
    private void OnGenerateRules()
    {
        if (_currentGraph == null || _openDialog == null)
        {
            return;
        }

        var generated = AssemblyRuleGenerator.Generate(_currentGraph);
        var header = string.Format(Strings.ArchitecturalRules_Generated_Header, DateTime.Now);
        var newText = string.IsNullOrEmpty(generated)
            ? $"// {header}{Environment.NewLine}"
            : $"// {header}{Environment.NewLine}{Environment.NewLine}{generated.TrimEnd()}{Environment.NewLine}";

        _openDialog.RulesText = newText;

        // Re-validate so the user immediately sees that the generated rules are a clean baseline.
        OnValidateRules(newText);
    }

    private void OnApplicationExit(object sender, ExitEventArgs e)
    {
        _openDialog?.Close();
    }

    private void SetDirty(bool isDirty)
    {
        _isDirty = isDirty;
        if (_isDirty)
        {
            DataChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    ///     Direct analysis with rules from file (for command-line use)
    /// </summary>
    public RuleAnalysisResult Analyze(CodeGraph.Graph.CodeGraph graph, string fileToRules, MetricStore metricStore)
    {
        ParseAndStoreRules(File.ReadAllText(fileToRules));
        return RuleEngine.Execute(_rules, graph, metricStore);
    }

    private static string GetSampleRules()
    {
        return """
               // Sample rules
               // Lines starting with // are comments

               // Business layer should not access Data layer directly
               DENY MyApp.Business.** -> MyApp.Data.**

               // Exception: ALLOW never reports violations, it only suppresses
               // violations found by the other rules
               ALLOW MyApp.Business.Reporting.** -> MyApp.Data.**

               // Controllers may only access Services
               RESTRICT MyApp.Controllers.** -> MyApp.Services.**

               // Core components may not depend on UI
               DENY MyApp.Core.** -> MyApp.UI.**

               // Completely isolated, define exceptions with ALLOW
               ISOLATE MyApp.Meta.**

               // The domain - the element and everything below it - must be free of
               // dependency cycles, including cycles that only exist between namespaces.
               NOCYCLES MyApp.Domain

               // Specific class restrictions
               DENY MyApp.Models.User -> MyApp.Data.Database

               // At most 15 percent of all types may sit inside a dependency cycle
               MAXCYCLICITY = 15

               // No method in the business layer longer than 50 code lines.
               // Every metric rule stands on its own - two MAXLINES rules whose patterns
               // overlap are both checked, the narrower one does not override the wider one.
               MAXLINES MyApp.Business.** = 50
               """;
    }

    private void ParseAndStoreRules(string rulesText)
    {
        _rules = RuleParser.ParseRules(rulesText);

        if (!_isDirty && _rulesText != rulesText)
        {
            SetDirty(true);
        }

        _rulesText = rulesText;
    }
}