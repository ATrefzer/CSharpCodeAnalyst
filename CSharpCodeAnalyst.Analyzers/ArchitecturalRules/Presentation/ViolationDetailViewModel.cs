using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.Analyzers.ArchitecturalRules.Presentation;

/// <summary>
///     A line in the detail view of a violation, either a violating relationship or a violating code
///     element. Note that a view model is created for each source location of a relationship.
/// </summary>
public class ViolationDetailViewModel
{
    public ViolationDetailViewModel(
        CodeElement sourceElement,
        CodeElement targetElement,
        Relationship relationship,
        SourceLocation? source,
        int locationIndex = 0,
        int number = 0)
    {
        SourceLocation = source ?? sourceElement.SourceLocations.FirstOrDefault();
        PreviewTitle = $"{sourceElement.Name} → {targetElement.Name}";

        if (relationship.SourceLocations.Count > 0)
        {
            PreviewLocations = relationship.SourceLocations;
            PreviewInitialIndex = Math.Clamp(locationIndex, 0, relationship.SourceLocations.Count - 1);
        }
        else
        {
            PreviewLocations = sourceElement.SourceLocations;
            PreviewInitialIndex = 0;
        }

        if (number > 0)
        {
            Description = $"{sourceElement.FullName} → {targetElement.FullName} ({number})";
        }
        else
        {
            Description = $"{sourceElement.FullName} → {targetElement.FullName}";
        }
    }

    /// <summary>A code element that broke the threshold of a metric rule, annotated with its value.</summary>
    public ViolationDetailViewModel(CodeElement element, string formattedValue)
    {
        SourceLocation = element.SourceLocations.FirstOrDefault();
        PreviewTitle = $"{element.ElementType}: {element.Name}";
        PreviewLocations = element.SourceLocations;
        PreviewInitialIndex = 0;
        Description = $"{element.FullName} ({formattedValue})";
    }

    /// <summary>A code element participating in a dependency cycle.</summary>
    public ViolationDetailViewModel(CodeElement element)
    {
        SourceLocation = element.SourceLocations.FirstOrDefault();
        PreviewTitle = $"{element.ElementType}: {element.Name}";
        PreviewLocations = element.SourceLocations;
        PreviewInitialIndex = 0;
        Description = element.FullName;
    }

    public string Description { get; }
    public SourceLocation? SourceLocation { get; }
    public string PreviewTitle { get; }
    public IReadOnlyList<SourceLocation> PreviewLocations { get; }
    public int PreviewInitialIndex { get; }
}
