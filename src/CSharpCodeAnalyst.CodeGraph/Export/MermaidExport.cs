using System.Text;
using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.CodeGraph.Export;

/// <summary>
///     Exports a CodeGraph to Mermaid classDiagram syntax (requires Mermaid &gt;= 11.15.0 for nested
///     namespaces). Mirrors <see cref="PlantUmlExport" /> via <see cref="UmlClassDiagramModel" />:
///     - Type inheritance (<c>--|&gt;</c>) and interface realization (<c>..|&gt;</c>)
///     - Field references to other types are mapped to a directed association (<c>--&gt;</c>)
///     - All other dependencies from source to target types (deep, like calls) are mapped to a weak
///       dependency (<c>..&gt;</c>).
///
///     Every type receives a sanitized full-name identifier alongside a quoted display label
///     (<c>class Alias["Label"]</c>) so namespace/type name collisions and generic vs. non-generic
///     types (e.g. <c>Cache</c> vs. <c>Cache&lt;T&gt;</c>) stay distinct.
/// </summary>
public class MermaidExport
{
    public string Export(Graph.CodeGraph graph)
    {
        return ExportClass(graph);
    }

    /// <summary>
    ///     Exports the CodeGraph to Mermaid classDiagram syntax and returns the result as a string.
    /// </summary>
    private static string ExportClass(Graph.CodeGraph graph)
    {
        var builder = new StringBuilder();

        builder.AppendLine("classDiagram");
        builder.AppendLine();

        // Root containers: assemblies and namespaces (nested namespaces require Mermaid >= 11.15.0)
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

        return builder.ToString();
    }

    private static void WriteContainerRecursive(StringBuilder builder, CodeElement containerNode, string indent)
    {
        var containerName = SanitizeNamespaceName(containerNode.Name);

        builder.AppendLine($"{indent}namespace {containerName} {{");

        // Write child namespaces (hierarchical nesting, Mermaid >= 11.15.0)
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
        var alias = SanitizeIdentifier(node.FullName);
        var displayName = SanitizeLabel(node.Name);
        var stereotype = UmlClassDiagramModel.GetClassStereotype(node.ElementType);
        var members = UmlClassDiagramModel.GetOrderedMembers(node).ToList();

        if (string.IsNullOrEmpty(stereotype) && members.Count == 0)
        {
            builder.AppendLine($"{indent}class {alias}[\"{displayName}\"]");
            return;
        }

        builder.AppendLine($"{indent}class {alias}[\"{displayName}\"] {{");

        if (!string.IsNullOrEmpty(stereotype))
        {
            builder.AppendLine($"{indent}    <<{stereotype}>>");
        }

        foreach (var member in members)
        {
            var memberLine = FormatClassMember(member);
            builder.AppendLine($"{indent}    {memberLine}");
        }

        builder.AppendLine($"{indent}}}");
    }

    private static void WriteClassDiagramRelationships(StringBuilder builder, Graph.CodeGraph graph)
    {
        var orderedDependencies = UmlClassDiagramModel.CalculateArrows(graph);
        foreach (var (sourceAlias, targetAlias, umlArrowType) in UmlClassDiagramModel.ResolveArrows(
                     orderedDependencies, node => SanitizeIdentifier(node.FullName)))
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
        }
    }

    /// <summary>
    ///     Produces a valid Mermaid class identifier from a full path. Every non-alphanumeric character
    ///     (including dots, hyphens, angle brackets, commas, and spaces) becomes an underscore so class IDs
    ///     cannot collide with namespaces or break the Mermaid parser.
    /// </summary>
    private static string SanitizeIdentifier(string fullPath)
    {
        var sb = new StringBuilder(fullPath.Length);
        foreach (var ch in fullPath)
        {
            sb.Append(IsAsciiLetterOrDigit(ch) || ch == '_' ? ch : '_');
        }

        return sb.ToString();
    }

    /// <summary>
    ///     Produces a valid Mermaid namespace identifier. Dots are preserved because Mermaid &gt;= 11.15.0
    ///     supports dotted namespace names alongside nested namespace blocks.
    /// </summary>
    private static string SanitizeNamespaceName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            sb.Append(IsAsciiLetterOrDigit(ch) || ch is '_' or '.' ? ch : '_');
        }

        return sb.ToString();
    }

    /// <summary>
    ///     Prepares a type name for a quoted Mermaid class label (<c>["..."]</c>). Angle brackets are mapped
    ///     to Mermaid's tilde generic syntax (<c>~T~</c>) so Mermaid's HTML/SVG label parser does not treat
    ///     type parameters such as <c>&lt;T&gt;</c> or <c>&lt;B,I&gt;</c> as HTML tags.
    /// </summary>
    private static string SanitizeLabel(string label)
    {
        return label
            .Replace("\"", "&quot;")
            .Replace("\n", " ")
            .Replace("\r", " ")
            .Replace("<", "~")
            .Replace(">", "~");
    }

    /// <summary>
    ///     Formats a member line inside a Mermaid class body. Generic brackets are converted to Mermaid's
    ///     tilde notation (<c>Add~TResult~()</c>); a leading <c>&lt;</c> (e.g. compiler-generated
    ///     <c>&lt;Main&gt;$</c>) is replaced with <c>_</c> instead of <c>~</c> because a leading tilde is
    ///     parsed by Mermaid as package/internal visibility.
    /// </summary>
    private static string FormatClassMember(CodeElement member)
    {
        var name = member.Name
            .Replace("\"", "&quot;")
            .Replace("\n", " ")
            .Replace("\r", " ")
            .Replace("{", "(")
            .Replace("}", ")");

        if (name.StartsWith('<'))
        {
            name = "_" + name[1..];
        }

        name = name.Replace("<", "~").Replace(">", "~");

        var suffix = member.ElementType switch
        {
            CodeElementType.Method => "()",
            _ => ""
        };
        return $"{name}{suffix}";
    }

    private static bool IsAsciiLetterOrDigit(char ch)
    {
        return ch is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9');
    }
}
