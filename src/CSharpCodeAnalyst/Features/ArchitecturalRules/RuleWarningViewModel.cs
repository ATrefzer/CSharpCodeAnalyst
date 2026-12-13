namespace CSharpCodeAnalyst.Features.ArchitecturalRules;

/// <summary>
///     Single warning row in the architectural rules banner, carrying the 1-based line number of
///     the offending rule so clicking jumps directly to it in the editor.
/// </summary>
public sealed class RuleWarningViewModel(string message, int lineNumber)
{
    public string Message { get; } = message;
    public int LineNumber { get; } = lineNumber;
    public bool HasLineNumber => LineNumber > 0;
    public string LineNumberLabel => LineNumber > 0 ? $"L{LineNumber}" : string.Empty;
}
