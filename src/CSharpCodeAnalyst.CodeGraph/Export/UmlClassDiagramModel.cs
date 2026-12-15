using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.CodeGraph.Export;

/// <summary>
///     Format-independent UML class diagram projection shared by <see cref="PlantUmlExport" /> and
///     <see cref="MermaidExport" />: container/type/member selection, stereotype mapping, and relationship
///     lifting into prioritized UML arrows.
/// </summary>
internal static class UmlClassDiagramModel
{
    internal static List<CodeElement> GetRootContainers(Graph.CodeGraph graph)
    {
        return graph.Nodes.Values
            .Where(n => n.ElementType is CodeElementType.Assembly or CodeElementType.Namespace &&
                        n.Parent == null)
            .ToList();
    }

    internal static List<CodeElement> GetRootTypes(Graph.CodeGraph graph)
    {
        return graph.Nodes.Values
            .Where(n => IsClassDiagramType(n.ElementType) &&
                        (n.Parent == null ||
                         !graph.Nodes.TryGetValue(n.Parent.Id, out var parent) ||
                         parent.ElementType is not (CodeElementType.Namespace or CodeElementType.Assembly)))
            .ToList();
    }

    internal static IEnumerable<CodeElement> GetOrderedMembers(CodeElement typeNode)
    {
        return typeNode.Children
            .Where(c => IsMemberType(c.ElementType))
            .OrderBy(c => c.ElementType)
            .ThenBy(c => c.Name);
    }

    internal static bool IsClassDiagramType(CodeElementType elementType)
    {
        return elementType is CodeElementType.Class or
            CodeElementType.Interface or
            CodeElementType.Struct or
            CodeElementType.Enum or
            CodeElementType.Record or
            CodeElementType.Delegate;
    }

    internal static bool IsMemberType(CodeElementType elementType)
    {
        return elementType is CodeElementType.Method or
            CodeElementType.Property or
            CodeElementType.Field or
            CodeElementType.Event;
    }

    internal static string GetClassStereotype(CodeElementType elementType)
    {
        return elementType switch
        {
            CodeElementType.Interface => "interface",
            CodeElementType.Struct => "struct",
            CodeElementType.Enum => "enumeration",
            CodeElementType.Record => "record",
            CodeElementType.Delegate => "delegate",
            _ => ""
        };
    }

    /// <summary>
    ///     Aggregates the element-level relationships into one arrow per pair of class-diagram types,
    ///     keeping the strongest arrow (Inherits &gt; Implements &gt; Association &gt; weak dependency).
    ///     Single pass over the relationships (plus an element-to-owning-types index).
    /// </summary>
    internal static List<UmlDependency> CalculateArrows(Graph.CodeGraph graph)
    {
        var typeNodes = graph.Nodes.Values.Where(n => IsClassDiagramType(n.ElementType)).ToList();
        var allRelationships = graph.GetAllRelationships().ToHashSet();

        // Map every element to the class-diagram types that own it (itself and any enclosing types -
        // this mirrors the old "cluster = type.GetChildrenIncludingSelf()". Usually exactly one entry,
        // more only for nested types).
        var ownerTypes = BuildOwnerTypeIndex(typeNodes);

        // Strongest arrow per (sourceTypeId, targetTypeId) pair.
        var best = new Dictionary<(string Source, string Target), UmlDependency>();

        foreach (var relationship in allRelationships)
        {
            if (relationship.Type is RelationshipType.Bundled or RelationshipType.Containment)
            {
                continue;
            }

            if (!ownerTypes.TryGetValue(relationship.SourceId, out var sourceOwners) ||
                !ownerTypes.TryGetValue(relationship.TargetId, out var targetOwners))
            {
                continue;
            }

            var sourceIsField = graph.Nodes[relationship.SourceId].ElementType == CodeElementType.Field;

            foreach (var sourceType in sourceOwners)
            {
                foreach (var targetType in targetOwners)
                {
                    var arrow = ClassifyArrow(relationship, sourceType, targetType, sourceIsField);
                    if (arrow is null)
                    {
                        continue;
                    }

                    var key = (sourceType.Id, targetType.Id);
                    if (!best.TryGetValue(key, out var existing) || arrow.Value > existing.Type)
                    {
                        best[key] = new UmlDependency(sourceType, targetType, arrow.Value);
                    }
                }
            }
        }

        // First process the stronger relationships, then the weak ones
        return best.Values.OrderByDescending(d => d.Type).ToList();
    }

    /// <summary>
    ///     Resolves dependencies to alias pairs in output order: inheritance/implements first, followed by
    ///     the strongest non-inheritance dependency per (sourceAlias, targetAlias) pair so an alias
    ///     collision never emits a weak dependency alongside a directed association.
    /// </summary>
    internal static IEnumerable<ResolvedUmlArrow> ResolveArrows(
        List<UmlDependency> orderedDependencies,
        Func<CodeElement, string> getAlias)
    {
        foreach (var (sourceNode, targetNode, arrowType) in orderedDependencies.Where(IsInheritsOrImplements))
        {
            if (!IsClassDiagramType(targetNode.ElementType))
            {
                continue;
            }

            yield return new ResolvedUmlArrow(getAlias(sourceNode), getAlias(targetNode), arrowType);
        }

        var processedRelationships = new HashSet<(string, string)>();
        foreach (var (sourceNode, targetNode, arrowType) in orderedDependencies.Where(d => !IsInheritsOrImplements(d)))
        {
            if (!IsClassDiagramType(targetNode.ElementType))
            {
                continue;
            }

            var sourceAlias = getAlias(sourceNode);
            var targetAlias = getAlias(targetNode);

            if (!processedRelationships.Add((sourceAlias, targetAlias)))
            {
                // Don't add a weak dependency when there is already an association
                continue;
            }

            yield return new ResolvedUmlArrow(sourceAlias, targetAlias, arrowType);
        }

        static bool IsInheritsOrImplements(UmlDependency d)
        {
            return d.Type is UmlArrowType.Inherits or UmlArrowType.Implements;
        }
    }

    /// <summary>
    ///     Classifies a single relationship into the UML arrow between two candidate owner types, or null
    ///     if it does not contribute. Mirrors the original priority: type-level Inherits/Implements, then a
    ///     field association to the target type, then a weak dependency for any other call/use.
    /// </summary>
    private static UmlArrowType? ClassifyArrow(Relationship relationship, CodeElement sourceType,
        CodeElement targetType, bool sourceIsField)
    {
        // Type-level inheritance/implementation: the type nodes themselves are the endpoints.
        // Note self was added to the ownerType list.
        if (relationship.SourceId == sourceType.Id && relationship.TargetId == targetType.Id)
        {
            if (relationship.Type == RelationshipType.Implements)
            {
                return UmlArrowType.Implements;
            }

            if (relationship.Type == RelationshipType.Inherits)
            {
                return UmlArrowType.Inherits;
            }
        }

        // Association: a field points at the target type.
        if (sourceIsField && relationship.TargetId == targetType.Id)
        {
            return UmlArrowType.DirectedAssociation;
        }

        // Any other call/use between members of two different types.
        if (relationship.Type is RelationshipType.Calls or RelationshipType.Uses && sourceType.Id != targetType.Id)
        {
            return UmlArrowType.WeakDependency;
        }

        return null;
    }

    /// <summary>
    ///     Builds the element-id -> owning class-diagram types index. A type owns itself and every element
    ///     in its subtree (including the members of nested types), matching the former cluster definition.
    /// </summary>
    private static Dictionary<string, List<CodeElement>> BuildOwnerTypeIndex(List<CodeElement> typeNodes)
    {
        var index = new Dictionary<string, List<CodeElement>>();
        foreach (var typeNode in typeNodes)
        {
            foreach (var memberId in typeNode.GetChildrenIncludingSelf())
            {
                if (!index.TryGetValue(memberId, out var owners))
                {
                    owners = [];
                    index[memberId] = owners;
                }

                owners.Add(typeNode);
            }
        }

        return index;
    }
}

internal enum UmlArrowType
{
    WeakDependency,
    DirectedAssociation,
    Implements,
    Inherits
}

internal record UmlDependency(CodeElement Source, CodeElement Target, UmlArrowType Type);

internal record ResolvedUmlArrow(string SourceAlias, string TargetAlias, UmlArrowType Type);
