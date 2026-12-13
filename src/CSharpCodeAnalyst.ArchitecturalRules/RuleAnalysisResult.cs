namespace CSharpCodeAnalyst.ArchitecturalRules;

/// <summary>
///     A warning about a specific rule (e.g. a pattern that matched no code element), carrying the
///     1-based line number of that exact rule in the rules text (0 if unknown).
/// </summary>
public sealed record RuleWarning(string Message, int LineNumber = 0);

/// <summary>
///     Result of a rule analysis: the violations found plus warnings about rules
///     that could not take effect (e.g. patterns not matching any code element).
/// </summary>
public class RuleAnalysisResult
{
    public List<Violation> Violations { get; } = [];

    public List<string> Warnings { get; } = [];

    public List<RuleWarning> RuleWarnings { get; } = [];
}
