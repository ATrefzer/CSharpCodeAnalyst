using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.ArchitecturalRules.Rules;

/// <summary>
///     All RESTRICT rules whose source patterns overlap, evaluated as one rule. RESTRICT rules widen
///     each other: "A may only depend on B" and "A may only depend on C" together mean "A may only
///     depend on B or C". Checking them separately would make each rule report the other's permitted
///     dependencies as violations, so the group - not the single rule - is what gets validated and
///     what carries the resulting violation.
///     <para>
///         Overlap is decided on the <em>resolved</em> source sets, not the pattern text, so nested
///         patterns like "A.**" and "A.B.**" widen each other too. The union is deliberately
///         permissive: every element of the merged source set may use every target of the group,
///         even elements only some of the rules cover.
///     </para>
/// </summary>
public class RestrictRuleGroup : DependencyRule
{
    public RestrictRuleGroup(IEnumerable<RestrictRule> rules)
    {
        Rules = rules.ToList();
        Source = string.Join("; ", Sources);
        RuleText = string.Join("; ", Rules.Select(r => r.RuleText));

        // A group has no line of its own. Point at the first of its rules, so a violation still
        // leads back into the rules text.
        LineNumber = Rules.Count == 0 ? 0 : Rules.Min(r => r.LineNumber);
    }

    private List<RestrictRule> Rules { get; }

    /// <summary>The distinct 1-based line numbers of all rules merged into this group, sorted ascending.</summary>
    public IReadOnlyList<int> LineNumbers => Rules
        .Select(r => r.LineNumber)
        .Where(line => line > 0)
        .Distinct()
        .Order()
        .ToList();

    /// <summary>The distinct source patterns of the rules in the group.</summary>
    public IEnumerable<string> Sources
    {
        get => Rules.Select(r => r.Source).Distinct();
    }

    /// <summary>The distinct target patterns of the rules in the group.</summary>
    public IEnumerable<string> Targets
    {
        get => Rules.Select(r => r.Target).Distinct();
    }

    public HashSet<string> AllowedTargetIds { get; set; } = [];

    public override string DisplayName
    {
        get => "RESTRICT";
    }

    /// <summary>
    ///     A relationship violates the group when it leaves the source and does not end in any of the
    ///     allowed targets. <paramref name="targetIds" /> is unused: the targets of the whole group are
    ///     resolved by the engine into <see cref="AllowedTargetIds" /> before validation.
    /// </summary>
    public override List<Relationship> ValidateRule(
        HashSet<string> sourceIds,
        HashSet<string> targetIds,
        IEnumerable<Relationship> allRelationships)
    {
        var violations = new List<Relationship>();

        foreach (var relationship in allRelationships)
        {
            if (sourceIds.Contains(relationship.SourceId) && !AllowedTargetIds.Contains(relationship.TargetId))
            {
                violations.Add(relationship);
            }
        }

        return violations;
    }
}
