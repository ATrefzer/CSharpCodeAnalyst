using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using CSharpCodeAnalyst.ArchitecturalRules;
using CSharpCodeAnalyst.ArchitecturalRules.Rules;
using CSharpCodeAnalyst.AnalyzerSdk.Contracts;
using CSharpCodeAnalyst.AnalyzerSdk.Notifications;
using CSharpCodeAnalyst.AnalyzerSdk.Wpf;
using CSharpCodeAnalyst.CodeGraph.Metrics;
using CSharpCodeAnalyst.Shared.Tabs;
using AnalyzerStrings = CSharpCodeAnalyst.Resources.Strings;

namespace CSharpCodeAnalyst.Features.ArchitecturalRules;

/// <summary>
///     Dedicated workspace view model for defining, validating, and maintaining architectural rules.
///     Implements <see cref="ITabViewModel" /> so it plugs directly into <c>MainViewModel.DynamicTabs</c>
///     while retaining its rules text across tab close/reopen and persisting under the legacy
///     <see cref="PersistenceKey" /> key for full backwards compatibility with saved projects.
/// </summary>
public sealed class ArchitecturalRulesViewModel : ITabViewModel
{
    public const string TabId = "ArchitecturalRules";
    public const string PersistenceKey = "ArchitecturalRules";

    private const string RulesFileFilter = "Text files (*.txt)|*.txt|Rules files (*.rules)|*.rules|All files (*.*)|*.*";
    private const string SolutionPathPlaceholder = "<path-to-solution.sln>";
    private const string RulesPathPlaceholder = "<path-to-rules.txt>";

    private static readonly Regex ErrorLineRegex = new(@"\bline\s+(\d+)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly IPublisher _messaging;
    private readonly IUserNotification _userNotification;
    private readonly MetricStore _metricStore;
    private readonly List<RuleViolationViewModel> _allViolations = [];

    private CodeGraph.Graph.CodeGraph? _currentGraph;
    private List<RuleBase> _rules = [];
    private List<Violation> _lastViolations = [];

    // Stays empty until the user validates or a saved project is loaded. The sample rules are
    // only an editor placeholder and must never be persisted as if the user had written them.
    private string _persistedRulesText = string.Empty;
    private bool _isDirty;

    public ArchitecturalRulesViewModel(IPublisher messaging, IUserNotification userNotification, MetricStore metricStore)
    {
        _messaging = messaging;
        _userNotification = userNotification;
        _metricStore = metricStore;

        RulesText = GetSampleRules();

        ValidateCommand = new WpfCommand(Validate, () => _currentGraph is not null);
        LoadFileCommand = new WpfCommand(LoadFromFile);
        SaveFileCommand = new WpfCommand(SaveToFile);
        ClearCommand = new WpfCommand(ClearRules);
        GenerateRulesCommand = new WpfCommand(GenerateRules, () => _currentGraph is not null);
        RemoveUnusedRulesCommand = new WpfCommand(RemoveUnusedRules, () => _currentGraph is not null);
        AcceptBaselineCommand = new WpfCommand(AcceptBaseline, () => _currentGraph is not null && HasViolations);
        CopyCommandLineCommand = new WpfCommand(CopyCommandLine);
        ExpandAllCommand = new WpfCommand(() => SetAllExpanded(true), () => FilteredViolations.Count > 0);
        CollapseAllCommand = new WpfCommand(() => SetAllExpanded(false), () => FilteredViolations.Count > 0);
        ClearFilterCommand = new WpfCommand(() => FilterText = string.Empty, () => !string.IsNullOrEmpty(FilterText));
        JumpToParseErrorCommand = new WpfCommand(JumpToParseError, () => ParseErrorLine is > 0);
        JumpToRuleLineCommand = new WpfCommand<RuleViolationViewModel>(JumpToRuleLine, vm => vm is { LineNumber: > 0 });
        JumpToWarningLineCommand = new WpfCommand<RuleWarningViewModel>(JumpToWarningLine, vm => vm is { LineNumber: > 0 });
    }

    public string Id => TabId;

    public string Title => AnalyzerStrings.Analyzer_ArchitecturalRules_Label;

    public ICommand? CloseCommand { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised when persisted rules change so the project service marks the project dirty.</summary>
    public event EventHandler? DataChanged;

    /// <summary>Raised when the user clicks a parse error or a violated rule's line reference (1-based line number).</summary>
    public event Action<int>? ScrollToRuleLineRequested;

    public bool IsDirty => _isDirty;

    public string RulesText
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            OnPropertyChanged();
        }
    } = string.Empty;

    public string? RulesFilePath
    {
        get;
        private set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(RulesFileDisplayName));
            OnPropertyChanged(nameof(HasRulesFilePath));
        }
    }

    public bool HasRulesFilePath => !string.IsNullOrEmpty(RulesFilePath);

    public string RulesFileDisplayName =>
        string.IsNullOrEmpty(RulesFilePath) ? string.Empty : Path.GetFileName(RulesFilePath);

    public string ParseErrorMessage
    {
        get;
        private set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasParseError));
        }
    } = string.Empty;

    public int? ParseErrorLine
    {
        get;
        private set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasParseErrorLine));
            WpfCommand.RaiseCanExecuteChanged();
        }
    }

    public bool HasParseError => !string.IsNullOrEmpty(ParseErrorMessage);
    public bool HasParseErrorLine => ParseErrorLine is > 0;

    public bool HasValidated
    {
        get;
        private set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowInitialPrompt));
            OnPropertyChanged(nameof(IsClean));
            OnPropertyChanged(nameof(SummaryText));
        }
    }

    public bool ShowInitialPrompt => !HasValidated && !HasParseError;

    public bool IsClean => HasValidated && !HasParseError && _allViolations.Count == 0 && Warnings.Count == 0;

    public bool HasViolations => _allViolations.Count > 0;

    public bool HasFilteredViolations => FilteredViolations.Count > 0;

    public bool ShowNoFilterMatches => HasViolations && FilteredViolations.Count == 0 && !string.IsNullOrWhiteSpace(FilterText);

    public bool HasWarnings => Warnings.Count > 0;

    public string WarningsHeader => Warnings.Count == 1
        ? "1 warning"
        : $"{Warnings.Count} warnings";

    public string SummaryText
    {
        get
        {
            if (HasParseError)
            {
                return "Parse error";
            }

            if (!HasValidated)
            {
                return "Not validated";
            }

            var totalDetails = _allViolations.Sum(v => v.ViolationCount);
            if (_allViolations.Count == 0 && Warnings.Count == 0)
            {
                return AnalyzerStrings.Rules_Status_Clean;
            }

            if (_allViolations.Count == 0)
            {
                return $"{WarningsHeader} · no violations";
            }

            var rulesLabel = _allViolations.Count == 1 ? "1 rule" : $"{_allViolations.Count} rules";
            var violationsLabel = totalDetails == 1 ? "1 violation" : $"{totalDetails} violations";
            return Warnings.Count > 0
                ? $"{rulesLabel} · {violationsLabel} · {WarningsHeader}"
                : $"{rulesLabel} · {violationsLabel}";
        }
    }

    public string FilterText
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            OnPropertyChanged();
            ApplyFilter();
        }
    } = string.Empty;

    public ObservableCollection<RuleWarningViewModel> Warnings { get; } = [];

    public ObservableCollection<RuleViolationViewModel> FilteredViolations { get; } = [];

    public ICommand ValidateCommand { get; }
    public ICommand LoadFileCommand { get; }
    public ICommand SaveFileCommand { get; }
    public ICommand ClearCommand { get; }
    public ICommand GenerateRulesCommand { get; }
    public ICommand RemoveUnusedRulesCommand { get; }
    public ICommand AcceptBaselineCommand { get; }
    public ICommand CopyCommandLineCommand { get; }
    public ICommand ExpandAllCommand { get; }
    public ICommand CollapseAllCommand { get; }
    public ICommand ClearFilterCommand { get; }
    public ICommand JumpToParseErrorCommand { get; }
    public ICommand JumpToRuleLineCommand { get; }
    public ICommand JumpToWarningLineCommand { get; }

    public void LoadCodeGraph(CodeGraph.Graph.CodeGraph? graph)
    {
        _currentGraph = graph;
        ClearResults();
        WpfCommand.RaiseCanExecuteChanged();
    }

    public string? GetPersistentData()
    {
        SetDirty(false);

        if (string.IsNullOrEmpty(_persistedRulesText))
        {
            return null;
        }

        var persistentData = new PersistenceData
        {
            RulesText = _persistedRulesText
        };

        return JsonSerializer.Serialize(persistentData);
    }

    public void SetPersistentData(string? data)
    {
        RulesFilePath = null;
        ClearResults();

        if (string.IsNullOrEmpty(data))
        {
            _persistedRulesText = string.Empty;
            _rules.Clear();
            RulesText = GetSampleRules();
            SetDirty(false);
            return;
        }

        try
        {
            var persistentData = JsonSerializer.Deserialize<PersistenceData>(data);
            if (persistentData != null)
            {
                // Set directly instead of going through ParseAndStoreRules: loading a saved
                // project is not a user edit and must not mark the project dirty.
                _persistedRulesText = persistentData.RulesText ?? string.Empty;
                _rules = RuleParser.ParseRules(_persistedRulesText);
                RulesText = string.IsNullOrEmpty(_persistedRulesText) ? GetSampleRules() : _persistedRulesText;
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine(ex);
            _persistedRulesText = string.Empty;
            _rules.Clear();
            RulesText = GetSampleRules();
        }

        SetDirty(false);
    }

    public void Validate()
    {
        if (_currentGraph is null)
        {
            return;
        }

        try
        {
            ParseAndStoreRules(RulesText);
            ParseErrorMessage = string.Empty;
            ParseErrorLine = null;
        }
        catch (Exception ex)
        {
            ParseErrorMessage = ex.Message;
            ParseErrorLine = ExtractLineNumber(ex.Message);
            HasValidated = false;
            ClearViolationsAndWarnings();
            OnPropertyChanged(nameof(ShowInitialPrompt));
            OnPropertyChanged(nameof(SummaryText));
            return;
        }

        var result = RuleEngine.Execute(_rules, _currentGraph, _metricStore);
        _lastViolations = result.Violations;

        PopulateResults(result, _currentGraph);
    }

    private void PopulateResults(RuleAnalysisResult result, CodeGraph.Graph.CodeGraph graph)
    {
        Warnings.Clear();
        foreach (var warning in result.RuleWarnings)
        {
            Warnings.Add(new RuleWarningViewModel(warning.Message, warning.LineNumber));
        }

        _allViolations.Clear();
        var autoExpand = result.Violations.Count <= 3;
        foreach (var violation in result.Violations)
        {
            var vm = new RuleViolationViewModel(violation, graph, _messaging)
            {
                IsExpanded = autoExpand
            };
            _allViolations.Add(vm);
        }

        HasValidated = true;
        ApplyFilter();
        NotifyResultPropertiesChanged();
    }

    private void ApplyFilter()
    {
        FilteredViolations.Clear();
        foreach (var vm in _allViolations)
        {
            if (vm.ApplyFilter(FilterText))
            {
                FilteredViolations.Add(vm);
            }
        }

        OnPropertyChanged(nameof(HasFilteredViolations));
        OnPropertyChanged(nameof(ShowNoFilterMatches));
        WpfCommand.RaiseCanExecuteChanged();
    }

    private void ClearResults()
    {
        ParseErrorMessage = string.Empty;
        ParseErrorLine = null;
        HasValidated = false;
        ClearViolationsAndWarnings();
        NotifyResultPropertiesChanged();
    }

    private void ClearViolationsAndWarnings()
    {
        _lastViolations = [];
        _allViolations.Clear();
        FilteredViolations.Clear();
        Warnings.Clear();
    }

    private void NotifyResultPropertiesChanged()
    {
        OnPropertyChanged(nameof(ShowInitialPrompt));
        OnPropertyChanged(nameof(IsClean));
        OnPropertyChanged(nameof(HasViolations));
        OnPropertyChanged(nameof(HasFilteredViolations));
        OnPropertyChanged(nameof(ShowNoFilterMatches));
        OnPropertyChanged(nameof(HasWarnings));
        OnPropertyChanged(nameof(WarningsHeader));
        OnPropertyChanged(nameof(SummaryText));
        WpfCommand.RaiseCanExecuteChanged();
    }

    private void LoadFromFile()
    {
        var path = _userNotification.ShowOpenFileDialog(RulesFileFilter, AnalyzerStrings.ArchitecturalRules_LoadDialog_Title);
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        try
        {
            RulesText = File.ReadAllText(path);
            RulesFilePath = path;
            ClearResults();
        }
        catch (Exception ex)
        {
            _userNotification.ShowError(string.Format(AnalyzerStrings.ArchitecturalRules_LoadFileError_Message, ex.Message));
        }
    }

    private void SaveToFile()
    {
        var path = _userNotification.ShowSaveFileDialog(RulesFileFilter, AnalyzerStrings.ArchitecturalRules_SaveDialog_Title);
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        try
        {
            File.WriteAllText(path, RulesText);
            RulesFilePath = path;
            _userNotification.ShowSuccess(AnalyzerStrings.ArchitecturalRules_SaveFileSuccess_Message);
        }
        catch (Exception ex)
        {
            _userNotification.ShowError(string.Format(AnalyzerStrings.ArchitecturalRules_SaveFileError_Message, ex.Message));
        }
    }

    private void ClearRules()
    {
        if (string.IsNullOrWhiteSpace(RulesText))
        {
            RulesText = string.Empty;
            ClearResults();
            return;
        }

        if (_userNotification.AskYesNoQuestion(
                AnalyzerStrings.ArchitecturalRules_ClearConfirm_Message,
                AnalyzerStrings.ArchitecturalRules_ClearConfirm_Title))
        {
            RulesText = string.Empty;
            ClearResults();
        }
    }

    private void GenerateRules()
    {
        if (_currentGraph is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(RulesText) &&
            !_userNotification.AskYesNoQuestion(
                AnalyzerStrings.ArchitecturalRules_GenerateConfirm_Message,
                AnalyzerStrings.ArchitecturalRules_GenerateConfirm_Title))
        {
            return;
        }

        var generated = AssemblyRuleGenerator.Generate(_currentGraph);
        var header = string.Format(AnalyzerStrings.ArchitecturalRules_Generated_Header, DateTime.Now);
        var newText = string.IsNullOrEmpty(generated)
            ? $"// {header}{Environment.NewLine}"
            : $"// {header}{Environment.NewLine}{Environment.NewLine}{generated.TrimEnd()}{Environment.NewLine}";

        RulesText = newText;
        Validate();
    }

    private void RemoveUnusedRules()
    {
        if (_currentGraph is null)
        {
            return;
        }

        var (cleaned, removed) = RuleCleaner.RemoveUnusedRules(RulesText, _currentGraph);
        if (removed == 0)
        {
            _userNotification.ShowSuccess(AnalyzerStrings.Analyzer_ArchitecturalRules_Cleanup_NothingToRemove);
            return;
        }

        RulesText = cleaned;
        Validate();
        _userNotification.ShowSuccess(string.Format(AnalyzerStrings.Analyzer_ArchitecturalRules_Cleanup_Removed, removed));
    }

    private void AcceptBaseline()
    {
        if (_currentGraph is null || _lastViolations.Count == 0)
        {
            return;
        }

        var relaxed = BaselineGenerator.RelaxSystemMetricRules(RulesText, _lastViolations);
        var allowRules = BaselineGenerator.GenerateAllowRules(relaxed, _lastViolations, _currentGraph);

        var nothingToFreeze = string.IsNullOrEmpty(allowRules) && relaxed == RulesText;
        if (nothingToFreeze)
        {
            return;
        }

        RulesText = string.IsNullOrEmpty(allowRules) ? relaxed : AppendBaseline(relaxed, allowRules);
        Validate();
    }

    private void CopyCommandLine()
    {
        var rulesArg = string.IsNullOrEmpty(RulesFilePath) ? RulesPathPlaceholder : RulesFilePath;
        var commandLine =
            $"CSharpCodeAnalyst.Cli.exe -sln:\"{SolutionPathPlaceholder}\" -rules:\"{rulesArg}\"";

        try
        {
            Clipboard.SetText(commandLine);
            _userNotification.ShowSuccess(AnalyzerStrings.Rules_CommandLineCopied);
        }
        catch (Exception ex)
        {
            _userNotification.ShowError(ex.Message);
        }
    }

    private void SetAllExpanded(bool expanded)
    {
        foreach (var vm in FilteredViolations)
        {
            vm.IsExpanded = expanded;
        }
    }

    private void JumpToParseError()
    {
        if (ParseErrorLine is > 0)
        {
            ScrollToRuleLineRequested?.Invoke(ParseErrorLine.Value);
        }
    }

    private void JumpToRuleLine(RuleViolationViewModel? vm)
    {
        if (vm is { LineNumber: > 0 })
        {
            ScrollToRuleLineRequested?.Invoke(vm.LineNumber);
        }
    }

    private void JumpToWarningLine(RuleWarningViewModel? vm)
    {
        if (vm is { LineNumber: > 0 })
        {
            ScrollToRuleLineRequested?.Invoke(vm.LineNumber);
        }
    }

    private void ParseAndStoreRules(string rulesText)
    {
        _rules = RuleParser.ParseRules(rulesText);

        if (!_isDirty && _persistedRulesText != rulesText)
        {
            SetDirty(true);
        }

        _persistedRulesText = rulesText;
    }

    private void SetDirty(bool isDirty)
    {
        _isDirty = isDirty;
        if (_isDirty)
        {
            DataChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static string AppendBaseline(string rulesText, string generatedRules)
    {
        var newLine = Environment.NewLine;
        var header = string.Format(AnalyzerStrings.ArchitecturalRules_Baseline_Header, DateTime.Now);
        return $"{rulesText.TrimEnd()}{newLine}{newLine}// {header}{newLine}{generatedRules.TrimEnd()}{newLine}";
    }

    internal static int? ExtractLineNumber(string message)
    {
        var match = ErrorLineRegex.Match(message);
        return match.Success && int.TryParse(match.Groups[1].Value, out var line) && line > 0
            ? line
            : null;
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

    private void OnPropertyChanged([CallerMemberName] string propertyName = "")
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
