using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using CSharpCodeAnalyst.ArchitecturalRules;
using CSharpCodeAnalyst.ArchitecturalRules.Rules;
using CSharpCodeAnalyst.Resources;
using CSharpCodeAnalyst.AnalyzerSdk.Contracts;
using CSharpCodeAnalyst.AnalyzerSdk.Messages;
using CSharpCodeAnalyst.AnalyzerSdk.Wpf;

namespace CSharpCodeAnalyst.Features.ArchitecturalRules;

/// <summary>
///     Single violated rule in the architectural rules result view, carrying its expandable details
///     and commands to preview or open offending source locations.
/// </summary>
public class RuleViolationViewModel : INotifyPropertyChanged
{
    private readonly CodeGraph.Graph.CodeGraph _codeGraph;
    private readonly IPublisher _messaging;
    private readonly Violation _violation;
    private readonly List<ViolationDetailViewModel> _allDetails;

    public RuleViolationViewModel(Violation violation, CodeGraph.Graph.CodeGraph codeGraph, IPublisher messaging)
    {
        _violation = violation;
        _codeGraph = codeGraph;
        _messaging = messaging;

        RuleType = GetRuleTypeDisplayName();
        Source = GetSourceDisplayValue();
        Target = GetTargetDisplayValue();
        ViolationCount = GetViolationCount();
        LineNumber = _violation.Rule.LineNumber;

        _allDetails = CreateDetails();
        Details = new ObservableCollection<ViolationDetailViewModel>(_allDetails);
        OpenSourceLocationCommand = new WpfCommand<ViolationDetailViewModel>(OnOpenSourceLocation);
        PreviewCodeCommand = new WpfCommand<ViolationDetailViewModel>(OnPreviewCode, CanPreviewCode);
    }

    public string RuleType { get; }
    public string Source { get; }
    public string Target { get; }
    public int ViolationCount { get; }
    public int LineNumber { get; }
    public bool HasLineNumber => LineNumber > 0;
    public string LineNumberLabel => LineNumber > 0 ? $"L{LineNumber}" : string.Empty;
    public string LineNumberTooltip =>
        _violation.Rule is RestrictRuleGroup { LineNumbers.Count: > 1 } group
            ? $"Jump to first rule of group (lines {string.Join(", ", group.LineNumbers)})"
            : "Jump to this rule in the editor";
    public bool HasTarget => !string.IsNullOrEmpty(Target);
    public bool HasDetails => Details.Count > 0;

    public bool IsExpanded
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
    }

    public ObservableCollection<ViolationDetailViewModel> Details { get; }
    public ICommand OpenSourceLocationCommand { get; }
    public ICommand PreviewCodeCommand { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    ///     Filters <see cref="Details" /> against <paramref name="query" />. Returns <c>true</c> if the
    ///     rule itself matches (in which case all details stay visible) or if at least one detail matches.
    /// </summary>
    public bool ApplyFilter(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            ReplaceDetails(_allDetails);
            return true;
        }

        var trimmed = query.Trim();
        var ruleMatches = RuleType.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                          || Source.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                          || Target.Contains(trimmed, StringComparison.OrdinalIgnoreCase);

        if (ruleMatches)
        {
            ReplaceDetails(_allDetails);
            return true;
        }

        var matchingDetails = _allDetails
            .Where(d => d.Description.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (matchingDetails.Count == 0)
        {
            return false;
        }

        ReplaceDetails(matchingDetails);
        IsExpanded = true;
        return true;
    }

    private void ReplaceDetails(IReadOnlyList<ViolationDetailViewModel> items)
    {
        if (Details.Count == items.Count && Details.SequenceEqual(items))
        {
            return;
        }

        Details.Clear();
        foreach (var item in items)
        {
            Details.Add(item);
        }

        OnPropertyChanged(nameof(HasDetails));
    }

    private string GetRuleTypeDisplayName()
    {
        return _violation.Rule.DisplayName;
    }

    private int GetViolationCount()
    {
        return _violation.Rule switch
        {
            // A system metric rule is either violated or not - there is nothing to count.
            SystemMetricRule => 1,
            CodeElementMetricRule => _violation.ViolatingElements.Count,

            // The participants of the cycle - the same count the Cycles view shows as
            // "Element Count", so the group can be identified there.
            NoCyclesRule => _violation.CycleElements.Count,
            _ => _violation.ViolatingRelationships.Count
        };
    }

    private string GetSourceDisplayValue()
    {
        return _violation.Rule switch
        {
            // A system metric rule has no pattern; show the measured value instead.
            SystemMetricRule systemMetricRule when _violation.MetricValue.HasValue =>
                systemMetricRule.FormatValue(_violation.MetricValue.Value),
            CodeElementMetricRule elementMetricRule => elementMetricRule.Source.Length > 0
                ? elementMetricRule.Source
                : Strings.ArchitecturalRules_Scope_Everything,
            NoCyclesRule noCyclesRule => noCyclesRule.Source.Length > 0
                ? noCyclesRule.Source
                : Strings.ArchitecturalRules_Scope_Everything,

            // A group merges rules with overlapping sources; show every distinct source pattern.
            RestrictRuleGroup restrictRuleGroup => string.Join("\n", restrictRuleGroup.Sources),
            DependencyRule dependencyRule => dependencyRule.Source,
            _ => ""
        };
    }

    private string GetTargetDisplayValue()
    {
        return _violation.Rule switch
        {
            // The whole allowed set, not the target of the first rule of the group.
            RestrictRuleGroup restrictRuleGroup => string.Join("\n", restrictRuleGroup.Targets),
            TargetedDependencyRule targetedRule => targetedRule.Target,
            IsolateRule => "(isolated)",

            // The cycle group's name - the Cycles view shows the group under the same name, so
            // the user can find it there and analyze it further.
            NoCyclesRule => _violation.CycleName ?? "(cycle)",
            MetricRule metricRule =>
                string.Format(Strings.ArchitecturalRules_Metric_Max, metricRule.FormatValue(metricRule.Threshold)),
            _ => ""
        };
    }

    private List<ViolationDetailViewModel> CreateDetails()
    {
        return _violation.Rule switch
        {
            CodeElementMetricRule elementMetricRule => CreateDetailsForCodeElementMetricRule(elementMetricRule),
            NoCyclesRule => CreateDetailsForNoCyclesRule(),
            _ => CreateDetailsForViolatingRelationships()
        };
    }

    private List<ViolationDetailViewModel> CreateDetailsForViolatingRelationships()
    {
        var details = new List<ViolationDetailViewModel>();
        foreach (var relationship in _violation.ViolatingRelationships)
        {
            var sourceElement = _codeGraph.Nodes.GetValueOrDefault(relationship.SourceId);
            var targetElement = _codeGraph.Nodes.GetValueOrDefault(relationship.TargetId);

            if (sourceElement != null && targetElement != null)
            {
                if (relationship.SourceLocations.Count <= 1)
                {
                    var sourceLocation = relationship.SourceLocations.Any()
                        ? relationship.SourceLocations.Single()
                        : sourceElement.SourceLocations.FirstOrDefault();

                    details.Add(new ViolationDetailViewModel(sourceElement, targetElement, relationship, sourceLocation));
                }
                else
                {
                    for (var index = 0; index < relationship.SourceLocations.Count; index++)
                    {
                        var location = relationship.SourceLocations[index];
                        details.Add(new ViolationDetailViewModel(
                            sourceElement, targetElement, relationship, location, locationIndex: index, number: index + 1));
                    }
                }
            }
        }

        return details;
    }

    private List<ViolationDetailViewModel> CreateDetailsForNoCyclesRule()
    {
        var details = new List<ViolationDetailViewModel>();
        foreach (var element in _violation.CycleElements)
        {
            details.Add(new ViolationDetailViewModel(element));
        }

        return details;
    }

    private List<ViolationDetailViewModel> CreateDetailsForCodeElementMetricRule(CodeElementMetricRule elementMetricRule)
    {
        var details = new List<ViolationDetailViewModel>();
        foreach (var (element, value) in _violation.ViolatingElements)
        {
            details.Add(new ViolationDetailViewModel(element, elementMetricRule.FormatValue(value)));
        }

        return details;
    }

    private void OnOpenSourceLocation(ViolationDetailViewModel? detailViewModel)
    {
        if (detailViewModel?.SourceLocation is null)
        {
            return;
        }

        _messaging.Publish(new OpenSourceLocationRequest(detailViewModel.SourceLocation));
    }

    private static bool CanPreviewCode(ViolationDetailViewModel? detailViewModel)
    {
        return detailViewModel is { PreviewLocations.Count: > 0 };
    }

    private void OnPreviewCode(ViolationDetailViewModel? detailViewModel)
    {
        if (detailViewModel is not { PreviewLocations.Count: > 0 })
        {
            return;
        }

        _messaging.Publish(new PreviewCodeRequest(
            detailViewModel.PreviewTitle,
            detailViewModel.PreviewLocations,
            detailViewModel.PreviewInitialIndex));
    }

    private void OnPropertyChanged([CallerMemberName] string propertyName = "")
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
