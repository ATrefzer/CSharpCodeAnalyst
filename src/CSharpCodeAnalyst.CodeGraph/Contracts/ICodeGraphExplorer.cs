using CSharpCodeAnalyst.CodeGraph.Exploration;
using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.CodeGraph.Contracts;

public interface ICodeGraphExplorer
{
    SearchResult FindIncomingCalls(string id);
    SearchResult FindOutgoingCalls(string id);

    /// <summary>
    ///     Follows all incoming calls recursively.
    /// </summary>
    SearchResult FindIncomingCallsRecursive(string id);

    /// <summary>
    ///     Traces back callers of the given method. Includes also abstractions and their callers
    /// </summary>
    SearchResult FollowIncomingCallsHeuristically(string id);

    SearchResult FindFullInheritanceTree(string id);

    /// <summary>
    ///     Finds all relationships connect the given nodes.
    /// </summary>
    IEnumerable<Relationship> FindAllRelationships(HashSet<string> ids);

    /// <summary>
    ///     Like <see cref="FindAllRelationships" />, but each given node is expanded to itself plus all of
    ///     its descendants first. Finds relationships between children of the given nodes even when
    ///     those children are not yet present themselves (e.g. two methods of two selected classes, or
    ///     two methods buried deep in two selected assemblies, that call each other). The result
    ///     includes the newly discovered elements plus any intermediate hierarchy (namespaces, classes)
    ///     needed to connect them to a given root.
    /// </summary>
    SearchResult FindAllRelationshipsDeep(HashSet<string> ids);

    /// <summary>
    ///     Finds the shortest dependency paths between the given elements: the missing piece between
    ///     two elements the user knows are connected somehow, but not how.
    ///     Unlike <see cref="FindAllRelationshipsDeep" /> - which only reports direct relationships
    ///     between elements that are already part of the selection - this walks through arbitrary
    ///     intermediate elements and brings them into the result.
    ///     Every element is expanded to itself plus its descendants first, so selecting two classes
    ///     finds the concrete call chain between their methods. Each ordered pair is searched
    ///     separately, so both directions are covered.
    ///     Only relationships that are a real dependency (see
    ///     <see cref="RelationshipTypeExtensions.IsDependency" />) are followed. The hierarchy is not
    ///     a path: otherwise everything would be connected through a common ancestor.
    ///     For each pair, all paths of the shortest length are returned - a single path would hide
    ///     whether the connection is one thin wire or a bundle. Longer alternatives are not reported.
    /// </summary>
    /// <param name="ids">The selected elements. Fewer than two make no pair, the result is empty.</param>
    /// <param name="maxLength">
    ///     Maximum number of relationships in a path. Pairs whose shortest path is longer are
    ///     reported as not connected, so an unconnected selection does not pull in half the graph.
    /// </param>
    SearchResult FindPathsBetween(HashSet<string> ids, int maxLength);

    /// <summary>
    ///     Methods that implement or overload the given method
    /// </summary>
    SearchResult FindSpecializations(string id);

    /// <summary>
    ///     Methods that are implemented or overloaded by the given method
    /// </summary>
    SearchResult FindAbstractions(string id);

    SearchResult FindOutgoingRelationships(string id);
    SearchResult FindIncomingRelationships(string id);

    /// <summary>
    ///     Direct outgoing relationships of <paramref name="id" /> whose <see cref="Relationship.Type" />
    ///     is in <paramref name="allowedTypes" />.
    /// </summary>
    SearchResult FindOutgoingRelationships(string id, IReadOnlySet<RelationshipType> allowedTypes);

    /// <summary>
    ///     Direct incoming relationships of <paramref name="id" /> whose <see cref="Relationship.Type" />
    ///     is in <paramref name="allowedTypes" />.
    /// </summary>
    SearchResult FindIncomingRelationships(string id, IReadOnlySet<RelationshipType> allowedTypes);

    /// <summary>
    ///     Summarizes direct incoming relationships of <paramref name="id" /> (including its
    ///     <see cref="CodeElementType.PropertyAccessor" /> children when <paramref name="id" /> is a property)
    ///     grouped by <see cref="RelationshipType" />, counting both total distinct neighbors and distinct
    ///     neighbors still missing that relationship on <paramref name="canvasGraph" />.
    /// </summary>
    DirectionalRelationshipSummary SummarizeIncomingRelationships(
        Graph.CodeGraph canvasGraph,
        string id,
        Func<CodeElement, bool>? isElementVisible = null,
        Func<Relationship, bool>? isRelationshipVisible = null);

    /// <summary>
    ///     Summarizes direct outgoing relationships of <paramref name="id" /> (including its
    ///     <see cref="CodeElementType.PropertyAccessor" /> children when <paramref name="id" /> is a property)
    ///     grouped by <see cref="RelationshipType" />, counting both total distinct neighbors and distinct
    ///     neighbors still missing that relationship on <paramref name="canvasGraph" />.
    /// </summary>
    DirectionalRelationshipSummary SummarizeOutgoingRelationships(
        Graph.CodeGraph canvasGraph,
        string id,
        Func<CodeElement, bool>? isElementVisible = null,
        Func<Relationship, bool>? isRelationshipVisible = null);

    void LoadCodeGraph(CodeGraph.Graph.CodeGraph graph);

    /// <summary>
    ///     Drops any cached reverse-adjacency index so the next query rebuilds it from the current
    ///     graph. Call after mutating the loaded graph in place (e.g. virtual refactoring).
    /// </summary>
    void InvalidateIndex();

    /// <summary>
    ///     Counts direct dependency neighbors (incoming and outgoing separately) in the full graph
    ///     that have no visible dependency edge connecting them on <paramref name="canvasGraph" />,
    ///     for each eligible node in <paramref name="targetNodeIds" />. This covers both neighbors
    ///     not yet on the canvas and neighbors already on the canvas whose connecting edge has not
    ///     been added yet. Only real dependencies
    ///     (<see cref="RelationshipTypeExtensions.IsDependency" />) to non-external, visible neighbors
    ///     are counted. Entries where both counts are zero are omitted.
    /// </summary>
    Dictionary<string, MissingNeighborCount> CountMissingNeighbors(
        Graph.CodeGraph canvasGraph,
        IEnumerable<string> targetNodeIds,
        Func<CodeElement, bool>? isElementVisible = null,
        Func<Relationship, bool>? isRelationshipVisible = null);
    List<CodeElement> GetElements(List<string> ids);
    SearchResult FindParents(List<string> ids);

    /// <summary>
    ///     Completes the list of Ids such that at least the containing type is present.
    ///     If we already have a type the search stops.
    /// </summary>
    SearchResult FindMissingTypesForLonelyTypeMembers(HashSet<string> ids);

    /// <summary>
    ///     Finds the code elements missing between the given ids and the rest of the hierarchy they
    ///     belong to (e.g. a method and a namespace several levels above it on the canvas: the class and
    ///     any intermediate namespaces in between). Unlike <see cref="FindMissingTypesForLonelyTypeMembers" />
    ///     this never reaches beyond what is already known - a lonely element with no known ancestor at
    ///     all yields nothing.
    /// </summary>
    SearchResult FindGapsInHierarchy(HashSet<string> knownIds);

    /// <summary>
    ///     Like <see cref="FindGapsInHierarchy(HashSet{string})" />, but only walks the hierarchy from
    ///     <paramref name="idsToComplete" /> instead of every id in <paramref name="knownIds" /> - cheaper
    ///     when <paramref name="knownIds" /> is large (e.g. the whole canvas) and only a few ids actually
    ///     need completing (e.g. the elements just added).
    /// </summary>
    SearchResult FindGapsInHierarchy(HashSet<string> idsToComplete, HashSet<string> knownIds);

    SearchResult FindOutgoingRelationshipsDeep(string id);
    SearchResult FindIncomingRelationshipsDeep(string id);

    /// <summary>
    ///     Returns <paramref name="id"/> plus the ids of all PropertyAccessor children of
    ///     the element, looked up in the full code graph.
    ///     For any other element type the result contains only <paramref name="id"/> itself.
    /// </summary>
    IReadOnlyList<string> GetWithPropertyAccessors(string id);

    /// <summary>
    ///     Runs <paramref name="explore"/> for the given id. If the element is a Property,
    ///     also runs it for each PropertyAccessor child (from the full code graph) and merges
    ///     the results. For any other element type (including PropertyAccessor directly) only
    ///     the element itself is used.
    /// </summary>
    SearchResult ExploreWithAccessors(string id, Func<string, SearchResult> explore);
}