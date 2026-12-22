using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.CodeGraph.Declarations;

/// <summary>
///     How an inherited member and the interface member it satisfies are connected in a graph. In
///     <c>class Derived : Base, IRun</c> a call to <c>IRun.Run</c> runs <c>Base.Run</c>, but <c>Base</c> does
///     not know <c>IRun</c>, so there is no edge between the two members. What the graph does have is
///     <c>Base &lt;- Inherits - Derived - Implements -&gt; IRun</c>.
///     <para>
///         An <see cref="InheritedImplementation" /> is only what the parser saw at the import. Everyone who
///         uses it goes through <see cref="Find" />, so all of them agree on whether it still holds.
///     </para>
/// </summary>
/// <param name="Member">The member declared in the base class.</param>
/// <param name="ContractMember">The interface member it satisfies.</param>
/// <param name="ImplementingType">The type that inherits the member and implements the interface.</param>
/// <param name="Elements">Both members and all types on the way.</param>
/// <param name="Relationships">The edges between these types.</param>
public sealed record InheritedRoute(
    CodeElement Member,
    CodeElement ContractMember,
    CodeElement ImplementingType,
    IReadOnlyCollection<CodeElement> Elements,
    IReadOnlyCollection<Relationship> Relationships)
{
    /// <summary>
    ///     Null when the connection no longer exists, because a refactoring simulation removed one of the
    ///     elements or cut one of the edges.
    /// </summary>
    public static InheritedRoute? Find(Graph.CodeGraph graph, InheritedImplementation inherited)
    {
        if (graph.TryGetCodeElement(inherited.MemberId) is not { } member ||
            graph.TryGetCodeElement(inherited.ContractMemberId) is not { } contractMember ||
            graph.TryGetCodeElement(inherited.ImplementingTypeId) is not { } implementingType ||
            FindPathToBaseType(graph, implementingType, member.ContainingTypeOrSelf()) is not { } pathToBase ||
            FindPathToBaseType(graph, implementingType, contractMember.ContainingTypeOrSelf()) is not { } pathToInterface)
        {
            return null;
        }

        var relationships = pathToBase.Union(pathToInterface).ToList();
        var types = relationships.SelectMany(r => new[] { graph.Nodes[r.SourceId], graph.Nodes[r.TargetId] });
        return new InheritedRoute(member, contractMember, implementingType,
            types.Union([member, contractMember]).ToList(), relationships);
    }

    /// <summary>
    ///     The shortest chain of "Inherits" / "Implements" edges from a type up to one of its base types or
    ///     interfaces, or null when there is none.
    /// </summary>
    private static List<Relationship>? FindPathToBaseType(Graph.CodeGraph graph, CodeElement type, CodeElement? baseType)
    {
        if (baseType is null)
        {
            return null;
        }

        var reachedBy = new Dictionary<string, Relationship>();
        var queue = new Queue<CodeElement>();
        queue.Enqueue(type);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (current.Id == baseType.Id)
            {
                var path = new List<Relationship>();
                for (var id = baseType.Id; id != type.Id; id = reachedBy[id].SourceId)
                {
                    path.Add(reachedBy[id]);
                }

                return path;
            }

            foreach (var relationship in current.Relationships)
            {
                if (relationship.Type is RelationshipType.Inherits or RelationshipType.Implements &&
                    relationship.TargetId != type.Id &&
                    graph.Nodes.TryGetValue(relationship.TargetId, out var target) &&
                    reachedBy.TryAdd(target.Id, relationship))
                {
                    queue.Enqueue(target);
                }
            }
        }

        return null;
    }
}
