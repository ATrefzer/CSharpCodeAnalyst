using System.Text;
using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.CodeGraph.Export;

/// <summary>
///     Exports a CodeGraph to PlantUML syntax.
///     Following arrows are implemented
///     - Type inheritance and interface realization
///     - Field references to other types are mapped to a directed association
///     - All other dependencies from source to target types (deep, like calls) are mapped to a weak dependency.
/// 
///     Note: PlantUML can have conflicts when a type name matches a namespace name
///     (e.g., namespace Export and class Export). To avoid this, we use aliases for all types.
///     The alias is the type's FullName with dots replaced by underscores to prevent
///     PlantUML from interpreting it as a namespace hierarchy.
/// </summary>
public class PlantUmlExport
{
    public string Export(Graph.CodeGraph graph)
    {
        return ExportClass(graph);
    }

    /// <summary>
    ///     Exports the CodeGraph to PlantUML class diagram syntax and returns the result as a string.
    /// </summary>
    private string ExportClass(Graph.CodeGraph graph)
    {
        var builder = new StringBuilder();

        // PlantUML diagram header
        builder.AppendLine("@startuml");
        builder.AppendLine("!theme plain");
        builder.AppendLine("hide footbox");
        builder.AppendLine("hide circle");
        builder.AppendLine("set namespaceSeparator .");

        //builder.AppendLine("skinparam linetype polyline");
        //builder.AppendLine("skinparam linetype ortho");


        builder.AppendLine();


        // Root containers: assemblies and namespaces
        foreach (var container in UmlClassDiagramModel.GetRootContainers(graph))
        {
            WriteContainerRecursive(builder, container, "");
        }

        // Types not inside any assembly/namespace
        foreach (var typeNode in UmlClassDiagramModel.GetRootTypes(graph))
        {
            WriteTypeDefinition(builder, typeNode, "");
        }

        builder.AppendLine();

        // Relationships
        WriteClassDiagramRelationships(builder, graph);

        builder.AppendLine("@enduml");
        return builder.ToString();
    }

    // Recursive writer for assemblies and namespaces
    private static void WriteContainerRecursive(StringBuilder builder, CodeElement containerNode, string indent)
    {
        var containerName = SanitizeName(containerNode.Name, false);

        var keyword = containerNode.ElementType switch
        {
            CodeElementType.Assembly => "package",
            CodeElementType.Namespace => "namespace",
            _ => "package"
        };

        builder.AppendLine($"{indent}{keyword} {containerName} {{");

        // Write child namespaces
        foreach (var childNs in containerNode.Children.Where(c => c.ElementType == CodeElementType.Namespace))
        {
            WriteContainerRecursive(builder, childNs, indent + "    ");
        }

        // Write contained types
        foreach (var typeNode in containerNode.Children.Where(c => UmlClassDiagramModel.IsClassDiagramType(c.ElementType)))
        {
            WriteTypeDefinition(builder, typeNode, indent + "    ");
        }

        builder.AppendLine($"{indent}}}");
    }

    private static void WriteTypeDefinition(StringBuilder builder, CodeElement node, string indent)
    {
        // The label carries the name as written, angle brackets and all. PlantUML reads them as UML
        // formal type parameters and draws them in the dashed box at the corner of the class - the proper
        // notation for a generic type, and nothing is lost: a label "Pair<B,I>" keeps both parameters,
        // so they are not taken for the <b> and <i> markup tags either. Only the quote and the line
        // breaks are escaped.
        // HTML entities are NOT an option here (they were tried): a quoted label does not resolve them,
        // "Cache&lt;T&gt;" renders literally. Replacing the brackets is not one either - that was the old
        // behaviour and it made "Cache" and "Cache<T>" read the same.
        // The alias is an identifier and stays sanitized - a bracket there is a syntax error.
        var typeDisplayName = SanitizeLabel(node.Name);
        var alias = SanitizeName(node.FullName, true);

        // Always use alias syntax with full path as the identifier
        builder.AppendLine($"{indent}class \"{typeDisplayName}\" as {alias} {{");

        // Add class members (no visibility symbols)
        foreach (var member in UmlClassDiagramModel.GetOrderedMembers(node))
        {
            var memberLine = FormatClassMember(member);
            builder.AppendLine($"{indent}    {memberLine}");
        }

        builder.AppendLine($"{indent}}}");

        // Stereotype for specific types
        var stereotype = UmlClassDiagramModel.GetClassStereotype(node.ElementType);
        if (!string.IsNullOrEmpty(stereotype))
        {
            builder.AppendLine($"{indent}{alias} <<{stereotype}>>");
        }
    }

    /// <summary>
    ///     Writes relationships in class diagram.
    ///     While inheritance and implements are defined between types the dependencies are
    ///     calculated.
    /// </summary>
    private static void WriteClassDiagramRelationships(StringBuilder builder, Graph.CodeGraph graph)
    {
        var orderedDependencies = UmlClassDiagramModel.CalculateArrows(graph);
        foreach (var (sourceAlias, targetAlias, umlArrowType) in UmlClassDiagramModel.ResolveArrows(
                     orderedDependencies, node => SanitizeName(node.FullName, true)))
        {
            WriteUmlArrow(builder, sourceAlias, targetAlias, umlArrowType);
        }
    }

    private static void WriteUmlArrow(StringBuilder builder, string sourceClass, string targetClass,
        UmlArrowType umlArrowType)
    {
        if (umlArrowType == UmlArrowType.Inherits)
        {
            builder.AppendLine($"    {sourceClass} --|> {targetClass}");
        }
        else if (umlArrowType == UmlArrowType.Implements)
        {
            builder.AppendLine($"    {sourceClass} ..|> {targetClass}");
        }
        else if (umlArrowType == UmlArrowType.DirectedAssociation)
        {
            builder.AppendLine($"    {sourceClass} --> {targetClass}");
        }
        else if (umlArrowType == UmlArrowType.WeakDependency)
        {
            builder.AppendLine($"    {sourceClass} ..> {targetClass}");
            //builder.AppendLine($"    {sourceClass} --> {targetClass} : depends");
        }
    }

    private static string SanitizeName(string fullPath, bool replaceNamespaceSeparator)
    {
        var sanitized = fullPath.Replace("<", "_").Replace(">", "_").Replace(",", "_").Replace(" ", "_").Replace("-", "_");
        if (replaceNamespaceSeparator)
        {
            // We do not see the alias, but it must not contain the namespace separator!
            // Otherwise, plantuml builds the namespace hierarchy from the class name.
            // Note: An alias does also not support underscores in the name but this is handled above.
            sanitized = sanitized.Replace(".", "_");
        }

        return sanitized;
    }

    /// <summary>
    ///     Prepares a name for a quoted label or a member line: the quote would end the label, a line break
    ///     would end the line. Angle brackets are deliberately left as they are so a generic name reads the
    ///     way it is written; see the note in <see cref="WriteTypeDefinition" /> on why escaping them is not
    ///     an option.
    /// </summary>
    private static string SanitizeLabel(string label)
    {
        return label.Replace("\"", "\\\"").Replace("\n", " ").Replace("\r", " ");
    }

    private static string FormatClassMember(CodeElement member)
    {
        var name = SanitizeLabel(member.Name);
        var suffix = member.ElementType switch
        {
            CodeElementType.Method => "()",
            _ => ""
        };
        return $"{name}{suffix}";
    }
}