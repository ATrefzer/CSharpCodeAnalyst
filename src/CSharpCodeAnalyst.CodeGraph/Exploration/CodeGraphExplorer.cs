using CSharpCodeAnalyst.CodeGraph.Algorithms.Cycles;
using CSharpCodeAnalyst.CodeGraph.Contracts;
using CSharpCodeAnalyst.CodeGraph.Declarations;
using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.CodeGraph.Exploration;

/// <param name="externalContracts">
///     What the parser recorded beside the graph; read on every search, so a store that is refilled after
///     an import needs no further notice. The explorer uses the
///     <see cref="ExternalContractStore.InheritedImplementations" /> to get from an inherited member to the
///     interface it satisfies. Optional - without it the call tracing stops at such a member.
/// </param>
public class CodeGraphExplorer(ExternalContractStore? externalContracts = null) : ICodeGraphExplorer
{
    private Graph.CodeGraph? _codeGraph;

    // Lazy reverse-adjacency index (targetId -> incoming relationships). Built once on first
    // read and discarded on LoadCodeGraph / InvalidateIndex so unused sessions pay zero cost.
    private Dictionary<string, List<Relationship>>? _incomingByTarget;

    public void LoadCodeGraph(Graph.CodeGraph graph)
    {
        _codeGraph = graph;
        _incomingByTarget = null;
    }

    public void InvalidateIndex()
    {
        _incomingByTarget = null;
    }

    /// <summary>
    ///     For each node in <paramref name="targetNodeIds" /> counts the relationships of the full graph
    ///     (incoming and outgoing separately) that are not yet on <paramref name="canvasGraph" />.
    ///     The unit is the edge, identified by (source, target, type). This is the same count the
    ///     Incoming / Outgoing context menu shows, see <see cref="SummarizeIncomingRelationships" />.
    ///     Only the node itself is looked at (property accessors are separate nodes). External code is
    ///     treated like any other. Entries where both counts are zero are omitted.
    /// </summary>
    public Dictionary<string, MissingEdgeCount> CountMissingEdges(
        Graph.CodeGraph canvasGraph,
        IEnumerable<string> targetNodeIds)
    {
        ArgumentNullException.ThrowIfNull(canvasGraph);
        ArgumentNullException.ThrowIfNull(targetNodeIds);

        var result = new Dictionary<string, MissingEdgeCount>();
        if (_codeGraph is null)
        {
            return result;
        }

        foreach (var id in targetNodeIds)
        {
            if (!_codeGraph.Nodes.ContainsKey(id))
            {
                continue;
            }

            var missingIn = GetExplorableRelationships(id, incoming: true).Count(r => !IsOnCanvas(canvasGraph, r));
            var missingOut = GetExplorableRelationships(id, incoming: false).Count(r => !IsOnCanvas(canvasGraph, r));
            if (missingIn > 0 || missingOut > 0)
            {
                result[id] = new MissingEdgeCount(missingIn, missingOut);
            }
        }

        return result;
    }

    /// <summary>
    ///     The single definition of "what can be explored from a node": the node's own direct
    ///     relationships in one direction, without hierarchy / bundle edges and self loops, whose other
    ///     end exists in the full graph. Hide filters are deliberately not applied: they only affect
    ///     drawing, the edges exist and can be added.
    /// </summary>
    private IEnumerable<Relationship> GetExplorableRelationships(string id, bool incoming)
    {
        if (_codeGraph is null || !_codeGraph.Nodes.TryGetValue(id, out var element))
        {
            yield break;
        }

        IEnumerable<Relationship> relationships = incoming ? GetIncomingRelationships(id) : element.Relationships;
        foreach (var rel in relationships)
        {
            if (!rel.Type.IsExplorable() || rel.SourceId == rel.TargetId)
            {
                continue;
            }

            var neighborId = incoming ? rel.SourceId : rel.TargetId;
            if (_codeGraph.Nodes.ContainsKey(neighborId))
            {
                yield return rel;
            }
        }
    }

    // Relationship equality is (source, target, type), so this asks for exactly that edge.
    private static bool IsOnCanvas(Graph.CodeGraph canvasGraph, Relationship relationship)
    {
        // Both ends must be on the canvas; guards against inconsistent (e.g. deserialized) graphs.
        return canvasGraph.Nodes.ContainsKey(relationship.TargetId) &&
               canvasGraph.Nodes.TryGetValue(relationship.SourceId, out var canvasSource) &&
               canvasSource.Relationships.Contains(relationship);
    }

    private Dictionary<string, List<Relationship>> EnsureIncomingIndex()
    {
        if (_incomingByTarget is not null)
        {
            return _incomingByTarget;
        }

        var index = new Dictionary<string, List<Relationship>>();
        if (_codeGraph is not null)
        {
            foreach (var node in _codeGraph.Nodes.Values)
            {
                foreach (var relationship in node.Relationships)
                {
                    if (!index.TryGetValue(relationship.TargetId, out var list))
                    {
                        list = [];
                        index[relationship.TargetId] = list;
                    }

                    list.Add(relationship);
                }
            }
        }

        _incomingByTarget = index;
        return index;
    }

    private IReadOnlyList<Relationship> GetIncomingRelationships(string targetId)
    {
        var index = EnsureIncomingIndex();
        return index.TryGetValue(targetId, out var relationships) ? relationships : [];
    }

    public List<CodeElement> GetElements(List<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);

        if (_codeGraph is null)
        {
            return [];
        }

        List<CodeElement> elements = [];
        foreach (var id in ids)
        {
            if (_codeGraph.Nodes.TryGetValue(id, out var element))
            {
                elements.Add(element);
            }
        }

        return elements;
    }

    /// <summary>
    ///     Adds the containers for all low level elements like fields or methods
    ///     to give more context.
    ///     The method fills also any missing intermediate containers.
    /// </summary>
    public SearchResult FindMissingTypesForLonelyTypeMembers(HashSet<string> knownIds)
    {
        if (_codeGraph is null)
        {
            return new SearchResult([], []);
        }

        var parentIds = new HashSet<string>();

        foreach (var id in knownIds)
        {
            if (!_codeGraph.Nodes.TryGetValue(id, out var current))
            {
                continue; // Skip invalid id
            }

            // Walk up the parent chain of each non-container element and collect the missing containers.
            while (current.Parent is not null &&
                   CodeElementClassifier.GetContainerLevel(current.ElementType) == 0)
            {
                if (!knownIds.Contains(current.Parent.Id))
                {
                    parentIds.Add(current.Parent.Id);
                }

                current = current.Parent;
            }
        }

        // Fill also gaps.
        var gapFillingIds = FillGapsInHierarchy(knownIds, knownIds);
        var elementIds = gapFillingIds.Union(parentIds);

        var elements = elementIds.Select(p => _codeGraph.Nodes[p]).ToHashSet();
        return new SearchResult(elements, []);
    }

    /// <summary>
    ///     All relationships crossing the element's boundary outwards: the source is the element
    ///     or one of its descendants, the target lies outside. Relationships between two
    ///     descendants are internal and not part of the result.
    ///     The result contains the start element, the elements taking part in a found relationship
    ///     and the containers connecting those to the start element. The reached targets come
    ///     without their gaps filled. If the caller needs those, it runs
    ///     <see cref="FindGapsInHierarchy" /> or <see cref="FindMissingTypesForLonelyTypeMembers" />
    ///     on the result.
    /// </summary>
    public SearchResult FindOutgoingRelationshipsDeep(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (_codeGraph is null || !_codeGraph.Nodes.TryGetValue(id, out var element))
        {
            return new SearchResult([], []);
        }

        var subtree = element.GetChildrenIncludingSelf();
        var relationships = subtree
            .Where(_codeGraph.Nodes.ContainsKey)
            .SelectMany(nodeId => _codeGraph.Nodes[nodeId].Relationships)
            .Where(r => !subtree.Contains(r.TargetId))
            .ToList();

        return CollectDeepResult(element, relationships);
    }

    /// <summary>
    ///     All relationships crossing the element's boundary inwards: the target is the element
    ///     or one of its descendants, the source lies outside. Relationships between two
    ///     descendants are internal and not part of the result.
    ///     The result contains the start element, the elements taking part in a found relationship
    ///     and the containers connecting those to the start element. The found sources come
    ///     without their gaps filled. If the caller needs those, it runs
    ///     <see cref="FindGapsInHierarchy" /> or <see cref="FindMissingTypesForLonelyTypeMembers" />
    ///     on the result.
    /// </summary>
    public SearchResult FindIncomingRelationshipsDeep(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (_codeGraph is null || !_codeGraph.Nodes.TryGetValue(id, out var element))
        {
            return new SearchResult([], []);
        }

        var subtree = element.GetChildrenIncludingSelf();
        var relationships = subtree
            .SelectMany(GetIncomingRelationships)
            .Where(r => !subtree.Contains(r.SourceId))
            .ToList();

        return CollectDeepResult(element, relationships);
    }

    public SearchResult FindParents(List<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);

        if (_codeGraph is null)
        {
            return new SearchResult([], []);
        }

        var parents = new HashSet<CodeElement>();
        foreach (var id in ids)
        {
            if (_codeGraph.Nodes.TryGetValue(id, out var element))
            {
                if (element.Parent is not null)
                {
                    parents.Add(element.Parent);
                }
            }
        }

        return new SearchResult(parents, []);
    }

    /// <summary>
    ///     Returns all relationships that link the given nodes (ids).
    /// </summary>
    public IEnumerable<Relationship> FindAllRelationships(HashSet<string> ids)
    {
        if (_codeGraph is null)
        {
            return [];
        }

        return ids
            .Where(_codeGraph.Nodes.ContainsKey)
            .SelectMany(id => _codeGraph.Nodes[id].Relationships)
            .Where(d => ids.Contains(d.TargetId))
            .ToList();
    }

    /// <summary>
    ///     All relationships crossing the root element's boundary inwards or outwards.
    ///     The result however is limited to be contained in the given roots
    ///     The result contains the start element, the elements taking part in a found relationship
    ///     and the gap filling elements.
    /// 
    ///     FindIncomingRelationshipsDeep / FindOutgoingRelationshipsDeep have an open result. Here,
    ///     all new nodes are descendants of the root elements.
    /// </summary>
    public SearchResult FindAllRelationshipsDeep(HashSet<string> rootIds)
    {
        if (_codeGraph is null)
        {
            return new SearchResult([], []);
        }

        // Expanded set per id
        // To which selected root does an element belong. This may be more than one since
        // the roots may be nested (e.g. class and namespace are selected. Both contain same method.)
        var rootsByElement = new Dictionary<string, HashSet<string>>();
        foreach (var rootId in rootIds.Where(_codeGraph.Nodes.ContainsKey))
        {
            foreach (var id in _codeGraph.Nodes[rootId].GetChildrenIncludingSelf())
            {
                if (!rootsByElement.TryGetValue(id, out var roots))
                {
                    roots = [];
                    rootsByElement[id] = roots;
                }

                roots.Add(rootId);
            }
        }

        // Are there a source root s and a target root t that are different?” That is exactly the definition of a crossing edge.
        bool CrossesRoots(Relationship r)
        {
            return rootsByElement.TryGetValue(r.SourceId, out var sourceRoots) &&
                   rootsByElement.TryGetValue(r.TargetId, out var targetRoots) &&
                   sourceRoots.Any(s => targetRoots.Any(t => s != t));
        }

        var relationships = rootsByElement.Keys
            .Where(_codeGraph.Nodes.ContainsKey)
            .SelectMany(id => _codeGraph.Nodes[id].Relationships)
            .Where(CrossesRoots)
            .ToHashSet();

        // We collected all edges.
        var relationshipElementIds = relationships
            .SelectMany(r => new[] { r.SourceId, r.TargetId })
            .ToHashSet();

        // Found elements can be deep inside the given roots (e.g. two methods buried in two
        // selected assemblies). Fill in the namespaces/classes connecting them to a root that is
        // already known, so they don't end up added without their hierarchy.
        var knownIds = rootIds.Union(relationshipElementIds).ToHashSet();
        var gapIds = FillGapsInHierarchy(knownIds, knownIds);

        var elements = relationshipElementIds
            .Union(gapIds)
            .Union(rootIds) // to be self-contained
            .Where(_codeGraph.Nodes.ContainsKey)
            .Select(id => _codeGraph.Nodes[id])
            .ToHashSet();

        return new SearchResult(elements, relationships);
    }

   /// <summary>
   /// <inheritdoc/>
   /// </summary>
    public SearchResult FindPathsBetween(HashSet<string> ids, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(ids);

        if (_codeGraph is null || maxLength < 1)
        {
            return new SearchResult([], []);
        }

        var roots = ids.Where(_codeGraph.Nodes.ContainsKey).Select(id => _codeGraph.Nodes[id]).ToList();
        if (roots.Count < 2)
        {
            return new SearchResult([], []);
        }

        var subtrees = roots.ToDictionary(r => r.Id, r => r.GetChildrenIncludingSelf());

        // Built once for all pairs: the source-indexed dependency edges we are allowed to follow.
        var outgoing = _codeGraph.GetAllRelationships()
            .Where(r => r.Type.IsDependency())
            .ToLookup(r => r.SourceId);

        var pathIds = new HashSet<string>();
        var pathRelationships = new HashSet<Relationship>();

        foreach (var source in roots)
        {
            foreach (var target in roots)
            {
                if (source.Id == target.Id)
                {
                    continue;
                }

                // Nested selection (e.g. a class and the namespace containing it): every path would
                // start and end inside the same subtree, so the pair carries no information.
                if (subtrees[source.Id].Overlaps(subtrees[target.Id]))
                {
                    continue;
                }

                CollectShortestPaths(subtrees[source.Id], subtrees[target.Id], outgoing, maxLength,
                    pathIds, pathRelationships);
            }
        }

        if (pathIds.Count == 0)
        {
            return new SearchResult([], []);
        }

        // The elements found on a path can be buried anywhere. Fill in the namespaces/classes that
        // connect them to something already known, so they don't end up added without their hierarchy.
        var knownIds = pathIds.Union(ids).ToHashSet();
        var elements = knownIds
            .Union(FillGapsInHierarchy(knownIds, knownIds))
            .Where(_codeGraph.Nodes.ContainsKey)
            .Select(id => _codeGraph.Nodes[id])
            .ToHashSet();

        return new SearchResult(elements, pathRelationships);
    }

    /// <summary>
    ///     Breadth first search from all <paramref name="sources" /> at once, stopping at the first
    ///     level that reaches a target. Since BFS settles a node at its shortest distance, keeping
    ///     every predecessor found on that same level yields the predecessor DAG of all shortest
    ///     paths; walking it backwards from the reached targets collects them.
    ///     The elements and relationships found are added to the given sets.
    /// </summary>
    private void CollectShortestPaths(
        HashSet<string> sources,
        HashSet<string> targets,
        ILookup<string, Relationship> outgoing,
        int maxLength,
        HashSet<string> pathIds,
        HashSet<Relationship> pathRelationships)
    {
        
        // Step 1: Measure forwared
        var distance = sources.ToDictionary(id => id, _ => 0);
        var predecessors = new Dictionary<string, HashSet<string>>();
        var currentLevel = sources.ToList();
        var reachedTargets = new HashSet<string>();
        var depth = 0;

        while (currentLevel.Count > 0 /*no new nodes*/ && reachedTargets.Count == 0 /*found shortest path*/ && depth < maxLength)
        {
            depth++;
            var nextLevel = new List<string>();

            foreach (var current in currentLevel)
            {
                foreach (var relationship in outgoing[current])
                {
                    // Every edge is one hop, so the level order is the distance order: the first
                    // time we see an element, we see it at its shortest distance. A later, shorter
                    // route cannot exist - distance is only ever written as the current depth, and
                    // depth only grows, so knownDistance <= depth always holds and the two cases
                    // below are exhaustive. (With weighted edges this would need Dijkstra's
                    // relaxation instead: lower the distance and drop the predecessors collected
                    // so far.)
                    var next = relationship.TargetId;
                    if (!distance.TryGetValue(next, out var knownDistance))
                    {
                        distance[next] = depth;
                        predecessors[next] = [current];
                        nextLevel.Add(next);
                    }
                    else if (knownDistance == depth)
                    {
                        // Another equally short way into an element already seen on this level.
                        predecessors[next].Add(current);
                    }

                    // Anything settled on an earlier level is not part of a shortest path to here.
                    // Note: BFS finds the shortest path first.
                }
            }

            reachedTargets.UnionWith(nextLevel.Where(targets.Contains));
            currentLevel = nextLevel;
        }

        if (reachedTargets.Count == 0)
        {
            return;
        }

        // Step 2: Collect backward
        var queue = new Queue<string>(reachedTargets);
        var visited = new HashSet<string>(reachedTargets);
        pathIds.UnionWith(reachedTargets);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!predecessors.TryGetValue(current, out var parents))
            {
                continue; // A source: the path starts here.
            }

            foreach (var parent in parents)
            {
                pathIds.Add(parent);

                // The graph can hold several relationships for one hop (a call and a type usage).
                // They are all evidence for this step of the path.
                pathRelationships.UnionWith(outgoing[parent].Where(r => r.TargetId == current));

                if (visited.Add(parent))
                {
                    queue.Enqueue(parent);
                }
            }
        }
    }

    private const RelationshipAttribute EventSubscriptionMask =
        RelationshipAttribute.EventRegistration | RelationshipAttribute.EventUnregistration;

    public SearchResult FindIncomingCalls(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (_codeGraph is null || !_codeGraph.Nodes.TryGetValue(id, out var method))
        {
            return new SearchResult([], []);
        }

        var includeDeferredUses = method.ElementType is CodeElementType.Method or CodeElementType.Property or CodeElementType.PropertyAccessor;
        var handledEventIds = includeDeferredUses
            ? method.Relationships
                .Where(r => r.Type == RelationshipType.Handles)
                .Select(r => r.TargetId)
                .ToHashSet()
            : [];

        var calls = GetIncomingRelationships(method.Id)
            .Where(d =>
            {
                if (d.Type == RelationshipType.Calls)
                {
                    return true;
                }

                if (!includeDeferredUses || d.Type != RelationshipType.Uses)
                {
                    return false;
                }

                return !IsEventRegistrationMethodGroupUse(d, handledEventIds, _codeGraph);
            })
            .ToList();
        var callers = calls.Select(d => _codeGraph.Nodes[d.SourceId]);

        return new SearchResult(callers, calls);
    }

    /// <summary>
    ///     Returns true when a <c>Uses [IsMethodGroup]</c> edge exists solely because the source
    ///     subscribes/unsubscribes the target method to an internal event (<c>ev += Handler</c>).
    ///     For such an assignment the parser records three static facts:
    ///     1. <c>Handler -(Handles)-> Event</c>,
    ///     2. <c>Source -(Uses [EventRegistration|EventUnregistration])-> Event</c>, and
    ///     3. <c>Source -(Uses [IsMethodGroup])-> Handler</c> (the method group on the RHS of <c>+=</c>).
    ///     The registration site does not invoke the handler - the real call chain runs through
    ///     <c>Handles -> Event &lt;- Invokes</c>. Checking whether <c>Source</c> subscribes to any
    ///     event that <c>Handler</c> handles filters out that wiring noise while keeping lambdas
    ///     (<c>() => Foo()</c>), commands/delegates (<c>new WpfCommand(Foo)</c>), and handlers
    ///     attached to external events (where no internal <c>Handles</c> edge exists).
    /// </summary>
    private static bool IsEventRegistrationMethodGroupUse(
        Relationship use,
        HashSet<string> targetHandledEventIds,
        Graph.CodeGraph graph)
    {
        if (!use.HasAttribute(RelationshipAttribute.IsMethodGroup) || targetHandledEventIds.Count == 0)
        {
            return false;
        }

        if (!graph.Nodes.TryGetValue(use.SourceId, out var source))
        {
            return false;
        }

        return source.Relationships.Any(r =>
            r.Type == RelationshipType.Uses &&
            (r.Attributes & EventSubscriptionMask) != 0 &&
            targetHandledEventIds.Contains(r.TargetId));
    }


    /// <summary>
    ///     Follows the direct "Calls" edges to the callers, transitively. Unlike
    ///     <see cref="FollowIncomingCallsHeuristically" /> it does not follow abstractions
    ///     (interface or base declarations) or event handling, so callers that reach the method
    ///     through virtual dispatch or events are not found.
    /// </summary>
    public SearchResult FindIncomingCallsRecursive(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (_codeGraph is null || !_codeGraph.Nodes.TryGetValue(id, out var method))
        {
            return new SearchResult([], []);
        }

        var processingQueue = new Queue<CodeElement>();
        processingQueue.Enqueue(method);

        var foundCalls = new HashSet<Relationship>();
        var foundMethods = new HashSet<CodeElement>();

        var processed = new HashSet<string>();
        while (processingQueue.Count > 0)
        {
            var element = processingQueue.Dequeue();
            if (!processed.Add(element.Id))
            {
                continue;
            }

            var calls = GetIncomingRelationships(element.Id)
                .Where(d => d.Type == RelationshipType.Calls)
                .ToArray();
            foundCalls.UnionWith(calls);

            var methods = calls.Select(d => _codeGraph.Nodes[d.SourceId]).ToArray();
            foundMethods.UnionWith(methods);

            foreach (var methodToExplore in methods)
            {
                processingQueue.Enqueue(methodToExplore);
            }
        }

        return new SearchResult(foundMethods, foundCalls);
    }

    /// <summary>
    ///     This gives a heuristic only.
    ///     The graph model does not contain the information for analyzing dynamic behavior.
    ///     The result is the union over all paths: a caller is included if there is at least
    ///     one path under which it can reach the start method. The result does not depend on
    ///     the processing order.
    /// </summary>
    public SearchResult FollowIncomingCallsHeuristically(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (_codeGraph is null || !_codeGraph.Nodes.TryGetValue(id, out var start))
        {
            return new SearchResult([], []);
        }

        var graph = _codeGraph;

        // The forbidden set depends only on the method's container, and computing it walks the
        // whole inheritance structure - so it is cached per container for this search. The cached
        // set is shared read-only between contexts; CreateContextForCaller clones before it unions.
        var forbiddenByContainer = new Dictionary<string, HashSet<CodeElement>>();

        var processingQueue = new Queue<(CodeElement Element, Context Context)>();
        processingQueue.Enqueue((start, CreateContextForMethod(start)));

        var foundRelationships = new HashSet<Relationship>();

        // The start element is added for convenience, so the result is self-contained.
        var foundElements = new HashSet<CodeElement> { start };

        var inheritedImplementations = externalContracts?.InheritedImplementations ?? [];
        var inheritedByMember = inheritedImplementations.ToLookup(i => i.MemberId);
        var inheritedByContract = inheritedImplementations.ToLookup(i => i.ContractMemberId);

        // An element can be reached over several paths with different contexts. The context
        // (the forbidden call sources) is path dependent: implicit, "this" and "base" calls
        // and the abstraction walk pass the current context on, while instance, static and
        // extension calls and event invocations reset it. The desired semantics is
        // "is there ANY path?", so the element must contribute the callers allowed under
        // each arriving context.
        //
        // Therefore, we remember per element all forbidden sets it has been processed with.
        // A new context is skipped only if a previous pass was at least as permissive, i.e.
        // its forbidden set was a subset of the new one - that pass has already found
        // everything the new context could find. Otherwise, the element is processed again;
        // the found sets de-duplicate any overlap.
        //
        // Termination: forbidden sets are unions of finitely many hierarchy restrictions, so
        // per element only finitely many distinct sets exist, and each reprocessing registers
        // a set that no earlier registered set was a subset of.
        var processed = new Dictionary<string, List<HashSet<CodeElement>>>();

        while (processingQueue.Count > 0)
        {
            var (element, context) = processingQueue.Dequeue();
            if (!TryMarkProcessed(element, context))
            {
                continue;
            }

            if (element.ElementType == CodeElementType.Event)
            {
                var incoming = GetIncomingRelationships(element.Id);

                // The event may be declared on a base type or an interface.
                // The specialized events are the ones the publishers actually raise.
                var specializedEvents = Collect(
                    incoming.Where(d => d.Type is RelationshipType.Implements or RelationshipType.Overrides),
                    d => d.SourceId);
                AddToProcessingQueue(specializedEvents, context);
                AddToProcessingQueue(CollectInherited(inheritedByContract[element.Id], i => i.MemberId), context);

                // The publisher side is unrelated to
                // the subscriber's hierarchy, so continue as if the search started at the invoker.
                // Raising the event does not use virtual dispatch on "this": the handlers were
                // bound at registration time and are reached through the delegate's invocation list.
                var invokers = Collect(incoming.Where(d => d.Type == RelationshipType.Invokes), d => d.SourceId);
                foreach (var invoker in invokers)
                {
                    AddToProcessingQueue([invoker], CreateContextForMethod(invoker));
                }
            }

            // Properties take part in call chains like methods do:
            // accessor bodies are call sources and property accesses are modeled as calls.
            // When property accessors are split, the get_/set_ elements carry those calls instead.
            if (element.ElementType is CodeElementType.Method or CodeElementType.Property or CodeElementType.PropertyAccessor)
            {
                var incoming = GetIncomingRelationships(element.Id);

                // Follow the callers whose calls can dispatch to this element under the
                // current restrictions. Each caller gets the context for its kind of call.
                var calls = incoming.Where(d => d.Type == RelationshipType.Calls && context.IsCallAllowed(d));
                foreach (var call in calls)
                {
                    foundRelationships.Add(call);
                    var caller = graph.Nodes[call.SourceId];
                    foundElements.Add(caller);
                    AddToProcessingQueue([caller], CreateContextForCaller(call, caller, context));
                }

                // Deferred references (lambda invocations, method groups / delegates, XAML
                // handlers) are modeled as "Uses" rather than "Calls". Include the edge and its
                // source as a terminal endpoint so callback/lambda wiring sites are visible,
                // without falsely continuing the call chain past the wiring site.
                //
                // Pure internal event registrations (ev += Handler) are excluded here: the parser
                // records both Handler -(Handles)-> Event and Source -(Uses [IsMethodGroup])-> Handler,
                // and the registration site itself is not a caller - the real call chain is already
                // followed via Handles -> Event <- Invokes below. For external events (no Handles edge
                // in the graph), the Uses edge stays so the handler does not appear unreachable.
                var handledEventEdges = element.Relationships.Where(d => d.Type == RelationshipType.Handles).ToArray();
                var handledEventIds = handledEventEdges.Select(d => d.TargetId).ToHashSet();
                var uses = incoming.Where(use =>
                    use.Type == RelationshipType.Uses &&
                    context.IsCallAllowed(use) &&
                    !IsEventRegistrationMethodGroupUse(use, handledEventIds, graph));
                foreach (var use in uses)
                {
                    foundRelationships.Add(use);
                    foundElements.Add(graph.Nodes[use.SourceId]);
                }

                // The abstractions (interface or base declarations) may be called instead of
                // the concrete element. Follow them with the current restrictions.
                var abstractions = Collect(
                    element.Relationships.Where(d => d.Type is RelationshipType.Implements or RelationshipType.Overrides),
                    d => d.TargetId);
                AddToProcessingQueue(abstractions, context);
                AddToProcessingQueue(CollectInherited(inheritedByMember[element.Id], i => i.ContractMemberId, context), context);

                // If this element handles an event, the chain continues at the event.
                var handledEvents = Collect(handledEventEdges, d => d.TargetId);
                AddToProcessingQueue(handledEvents, context);
            }
        }

        return new SearchResult(foundElements, foundRelationships);


        // Adds the relationships and their adjacent elements (selected by id) to the result.
        HashSet<CodeElement> Collect(IEnumerable<Relationship> relationships, Func<Relationship, string> selectId)
        {
            var collected = relationships.ToArray();
            foundRelationships.UnionWith(collected);

            var elements = collected.Select(d => graph.Nodes[selectId(d)]).ToHashSet();
            foundElements.UnionWith(elements);
            return elements;
        }

        // The same step for a member that satisfies the interface of a derived type. There is no edge
        // between the two, so the result gets the types that connect them instead. When walking up from
        // a concrete member, a route through a forbidden sibling branch cannot dispatch to that member.
        HashSet<CodeElement> CollectInherited(IEnumerable<InheritedImplementation> inherited,
            Func<InheritedImplementation, string> selectId, Context? hierarchyFilter = null)
        {
            var elements = new HashSet<CodeElement>();
            foreach (var implementation in inherited)
            {
                if (hierarchyFilter is not null &&
                    implementation.ImplementingTypeId is not null &&
                    graph.Nodes.TryGetValue(implementation.ImplementingTypeId, out var implementingType) &&
                    hierarchyFilter.ForbiddenCallSourcesInHierarchy.Contains(implementingType))
                {
                    continue;
                }

                if (FindInheritedRoute(implementation) is { } route)
                {
                    foundRelationships.UnionWith(route.Relationships);
                    foundElements.UnionWith(route.Elements);
                    elements.Add(graph.Nodes[selectId(implementation)]);
                }
            }

            return elements;
        }

        // The call attributes describe how the current element was called. They decide
        // which restrictions apply when the search continues at the caller.
        Context CreateContextForCaller(Relationship call, CodeElement caller, Context context)
        {
            if (call.HasAttribute(RelationshipAttribute.IsBaseCall))
            {
                // A base call pins the runtime type to the caller's subtree.
                // The caller's hierarchy restrictions apply in addition to the current ones.
                var restricted = context.Clone();
                restricted.ForbiddenCallSourcesInHierarchy.UnionWith(GetForbiddenCallSources(caller));
                return restricted;
            }

            if (!call.DispatchesOnCurrentInstance())
            {
                // An instance, static or extension method call breaks the dispatch chain of the
                // current "this" instance. Continue as if the search started at the caller,
                // restricted to its hierarchy.
                return CreateContextForMethod(caller);
            }

            // Implicit and "this" calls stay within the current dispatch chain.
            return context;
        }

        // Creates the context for exploring the callers of the given method, as if the
        // search started there.
        Context CreateContextForMethod(CodeElement method)
        {
            return new Context(graph)
            {
                ForbiddenCallSourcesInHierarchy = GetForbiddenCallSources(method)
            };
        }

        HashSet<CodeElement> GetForbiddenCallSources(CodeElement method)
        {
            var container = GetMethodContainer(method);
            if (container is null)
            {
                return [];
            }

            if (!forbiddenByContainer.TryGetValue(container.Id, out var forbidden))
            {
                forbidden = GetForbiddenCallSourcesInHierarchy(container);
                forbiddenByContainer[container.Id] = forbidden;
            }

            return forbidden;
        }

        void AddToProcessingQueue(IEnumerable<CodeElement> elementsToExplore, Context context)
        {
            foreach (var elementToExplore in elementsToExplore)
            {
                processingQueue.Enqueue((elementToExplore, context));
            }
        }

        // Returns true if the element has to be processed with the given context.
        // See the comment at the declaration of "processed" for the semantics.
        bool TryMarkProcessed(CodeElement element, Context context)
        {
            var forbidden = context.ForbiddenCallSourcesInHierarchy;

            if (!processed.TryGetValue(element.Id, out var seenForbiddenSets))
            {
                seenForbiddenSets = [];
                processed[element.Id] = seenForbiddenSets;
            }

            if (seenForbiddenSets.Any(seen => seen.IsSubsetOf(forbidden)))
            {
                // A previous pass was at least as permissive. Nothing new to find.
                return false;
            }

            // Earlier, more restrictive sets are covered by the new pass and obsolete now.
            seenForbiddenSets.RemoveAll(seen => forbidden.IsSubsetOf(seen));

            // Keep a snapshot so later context mutations cannot corrupt the bookkeeping.
            seenForbiddenSets.Add(forbidden.ToHashSet());
            return true;
        }
    }

    /// <summary>
    ///     How an inherited member and the interface member it satisfies are connected. In
    ///     "class Derived : Base, IRun" a call to IRun.Run runs Base.Run, but Base does not know IRun, so
    ///     the graph has no edge between the two members. What it does have is
    ///     Base &lt;- Inherits - Derived - Implements -&gt; IRun, and that is returned together with both
    ///     members. Null when the connection no longer exists, because a refactoring simulation removed one
    ///     of the elements or cut one of the edges.
    /// </summary>
    private SearchResult? FindInheritedRoute(InheritedImplementation inherited)
    {
        if (_codeGraph is null ||
            inherited.MemberId is null ||
            inherited.ContractMemberId is null ||
            inherited.ImplementingTypeId is null ||
            !_codeGraph.Nodes.TryGetValue(inherited.MemberId, out var member) ||
            !_codeGraph.Nodes.TryGetValue(inherited.ContractMemberId, out var contractMember) ||
            !_codeGraph.Nodes.TryGetValue(inherited.ImplementingTypeId, out var implementingType) ||
            FindPathToBaseType(implementingType, GetMethodContainer(member)) is not { } pathToBase ||
            FindPathToBaseType(implementingType, GetMethodContainer(contractMember)) is not { } pathToInterface)
        {
            return null;
        }

        var relationships = pathToBase.Union(pathToInterface).ToList();
        var types = relationships.SelectMany(r => new[] { _codeGraph.Nodes[r.SourceId], _codeGraph.Nodes[r.TargetId] });
        return new SearchResult(types.Union([member, contractMember]), relationships);
    }

    /// <summary>
    ///     The shortest chain of "Inherits" / "Implements" edges from a type up to one of its base types or
    ///     interfaces, or null when there is none.
    /// </summary>
    private List<Relationship>? FindPathToBaseType(CodeElement type, CodeElement? baseType)
    {
        if (_codeGraph is null || baseType is null)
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
                    _codeGraph.Nodes.TryGetValue(relationship.TargetId, out var target) &&
                    reachedBy.TryAdd(target.Id, relationship))
                {
                    queue.Enqueue(target);
                }
            }
        }

        return null;
    }

    /// <summary>
    ///     Adds the inherited implementations to the result of a search for abstractions or specializations.
    /// </summary>
    private SearchResult WithInherited(IEnumerable<CodeElement> elements, IEnumerable<Relationship> relationships,
        Func<InheritedImplementation, bool> isMatch)
    {
        var routes = (externalContracts?.InheritedImplementations ?? [])
            .Where(isMatch)
            .Select(FindInheritedRoute)
            .OfType<SearchResult>()
            .ToList();

        return new SearchResult(
            elements.Union(routes.SelectMany(route => route.Elements)),
            relationships.Union(routes.SelectMany(route => route.Relationships)));
    }

    /// <summary>
    ///     subclass -- inherits--> baseclass
    /// </summary>
    public SearchResult FindFullInheritanceTree(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (_codeGraph is null || !_codeGraph.Nodes.TryGetValue(id, out var type))
        {
            return new SearchResult([], []);
        }

        var (types, relationships) = CollectFullInheritanceTree(type);

        return new SearchResult(types, relationships);
    }

    /// <summary>
    ///     x (source) -- derives from/overrides/implements --> y (target, search input)
    /// </summary>
    public SearchResult FindSpecializations(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (_codeGraph is null || !_codeGraph.Nodes.TryGetValue(id, out var element))
        {
            return new SearchResult([], []);
        }

        var relationships = GetIncomingRelationships(element.Id)
            .Where(d => d.Type is RelationshipType.Overrides or RelationshipType.Inherits or RelationshipType.Implements)
            .ToList();
        var specializations = relationships.Select(m => _codeGraph.Nodes[m.SourceId]).ToList();
        return WithInherited(specializations, relationships, inherited => inherited.ContractMemberId == element.Id);
    }

    /// <summary>
    ///     x (source, search input) -- derives from/overrides/implements --> y (target)
    /// </summary>
    public SearchResult FindAbstractions(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (_codeGraph is null || !_codeGraph.Nodes.TryGetValue(id, out var element))
        {
            return new SearchResult([], []);
        }

        var relationships = element.Relationships
            .Where(d =>
                d.Type is RelationshipType.Overrides or RelationshipType.Inherits or RelationshipType.Implements &&
                d.SourceId == element.Id).ToList();
        var abstractions = relationships.Select(m => _codeGraph.Nodes[m.TargetId]).ToList();
        return WithInherited(abstractions, relationships, inherited => inherited.MemberId == element.Id);
    }


    public SearchResult FindOutgoingCalls(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (_codeGraph is null || !_codeGraph.Nodes.TryGetValue(id, out var method))
        {
            return new SearchResult([], []);
        }

        var calls = method.Relationships
            .Where(d => d.Type == RelationshipType.Calls).ToList();
        var callees = calls.Select(m => _codeGraph.Nodes[m.TargetId]).ToList();
        return new SearchResult(callees, calls);
    }

    public SearchResult FindOutgoingRelationships(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (_codeGraph is null || !_codeGraph.Nodes.TryGetValue(id, out var element))
        {
            return new SearchResult([], []);
        }

        var relationships = element.Relationships;
        var targets = relationships.Select(m => _codeGraph.Nodes[m.TargetId]).ToList();
        return new SearchResult(targets, relationships);
    }

    public SearchResult FindOutgoingRelationships(string id, IReadOnlySet<RelationshipType> allowedTypes)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(allowedTypes);

        if (_codeGraph is null || allowedTypes.Count == 0 || !_codeGraph.Nodes.TryGetValue(id, out var element))
        {
            return new SearchResult([], []);
        }

        var relationships = element.Relationships
            .Where(r => allowedTypes.Contains(r.Type))
            .ToList();
        var targets = relationships
            .Where(r => _codeGraph.Nodes.ContainsKey(r.TargetId))
            .Select(r => _codeGraph.Nodes[r.TargetId])
            .ToList();
        return new SearchResult(targets, relationships);
    }

    public SearchResult FindIncomingRelationships(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (_codeGraph is null || !_codeGraph.Nodes.TryGetValue(id, out var element))
        {
            return new SearchResult([], []);
        }

        var relationships = GetIncomingRelationships(element.Id).ToList();

        var elements = relationships.Select(d => _codeGraph.Nodes[d.SourceId]);

        return new SearchResult(elements, relationships);
    }

    public SearchResult FindIncomingRelationships(string id, IReadOnlySet<RelationshipType> allowedTypes)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(allowedTypes);

        if (_codeGraph is null || allowedTypes.Count == 0 || !_codeGraph.Nodes.TryGetValue(id, out var element))
        {
            return new SearchResult([], []);
        }

        var relationships = GetIncomingRelationships(element.Id)
            .Where(r => allowedTypes.Contains(r.Type))
            .ToList();
        var sources = relationships
            .Where(r => _codeGraph.Nodes.ContainsKey(r.SourceId))
            .Select(r => _codeGraph.Nodes[r.SourceId])
            .ToList();
        return new SearchResult(sources, relationships);
    }

    public DirectionalRelationshipSummary SummarizeIncomingRelationships(Graph.CodeGraph canvasGraph, string id)
    {
        return SummarizeDirectionalRelationships(canvasGraph, id, incoming: true);
    }

    public DirectionalRelationshipSummary SummarizeOutgoingRelationships(Graph.CodeGraph canvasGraph, string id)
    {
        return SummarizeDirectionalRelationships(canvasGraph, id, incoming: false);
    }

    private DirectionalRelationshipSummary SummarizeDirectionalRelationships(
        Graph.CodeGraph canvasGraph,
        string id,
        bool incoming)
    {
        ArgumentNullException.ThrowIfNull(canvasGraph);
        ArgumentNullException.ThrowIfNull(id);

        var byType = GetExplorableRelationships(id, incoming)
            .GroupBy(r => r.Type)
            .OrderBy(g => (int)g.Key)
            .Select(g => new RelationshipTypeCount(g.Key, g.Count(), g.Count(r => !IsOnCanvas(canvasGraph, r))))
            .ToList();

        return new DirectionalRelationshipSummary(byType.Sum(t => t.Total), byType.Sum(t => t.Missing), byType);
    }

    public IReadOnlyList<string> GetWithPropertyAccessors(string id)
    {
        if (_codeGraph is null || !_codeGraph.Nodes.TryGetValue(id, out var element)
                               || element.ElementType != CodeElementType.Property)
        {
            return [id];
        }

        var ids = new List<string> { id };
        ids.AddRange(element.Children
            .Where(c => c.ElementType == CodeElementType.PropertyAccessor)
            .Select(c => c.Id));

        return ids;
    }

    public SearchResult ExploreWithAccessors(string id, Func<string, SearchResult> explore)
    {
        var ids = GetWithPropertyAccessors(id);

        var elements = new HashSet<CodeElement>();
        var relationships = new HashSet<Relationship>();

        // Always include the property and all its accessors as nodes so that
        // any relationship touching them has a valid endpoint in the result.
        foreach (var expandedId in ids)
        {
            if (_codeGraph?.Nodes.TryGetValue(expandedId, out var node) == true)
            {
                elements.Add(node);
            }
        }

        foreach (var expandedId in ids)
        {
            var result = explore(expandedId);
            elements.UnionWith(result.Elements);
            relationships.UnionWith(result.Relationships);
        }

        return new SearchResult(elements, relationships);
    }

    /// <summary>
    ///     Builds the result of the deep searches: the endpoints of the found relationships, the
    ///     code elements filling the gaps to the start element, and the start element itself so the
    ///     result is self-contained even when nothing was found.
    /// </summary>
    private SearchResult CollectDeepResult(CodeElement startElement, List<Relationship> relationships)
    {
        var relationshipElementIds = relationships
            .SelectMany(r => new[] { r.SourceId, r.TargetId })
            .ToHashSet();

        // The involved elements can sit deep inside the start element; fill in the containers
        // connecting them to it, so they are not added without their hierarchy.
        var knownIds = relationshipElementIds.Union([startElement.Id]).ToHashSet();
        var gapIds = FillGapsInHierarchy(knownIds, knownIds);

        var elements = relationshipElementIds
            .Union(gapIds)
            .Union([startElement.Id])
            .Where(_codeGraph!.Nodes.ContainsKey)
            .Select(i => _codeGraph!.Nodes[i])
            .ToHashSet();

        return new SearchResult(elements, relationships);
    }

    /// <summary>
    ///     The traversal behind <see cref="FindFullInheritanceTree" />.
    ///     Interfaces are included.
    /// </summary>
    private (HashSet<CodeElement> Types, HashSet<Relationship> Relationships) CollectFullInheritanceTree(CodeElement type)
    {
        // Include the interfaces.
        var baseTypes = GetBaseTypesRecursive(type, true);
        var derivedTypes = GetDerivedTypesRecursive(type, true);

        var types = baseTypes.Union(derivedTypes).Union([type]).ToHashSet();
        var typeIds = types.Select(t => t.Id).ToHashSet();

        // Get the relationships between the discovered types.
        var relationships = types
            .SelectMany(t => t.Relationships)
            .Where(r => r.Type is RelationshipType.Inherits or RelationshipType.Implements &&
                        typeIds.Contains(r.TargetId))
            .ToHashSet();

        return (types, relationships);
    }

    /// <summary>
    ///     The method finds and returns the missing code elements in the hierarchy.
    /// </summary>
    public SearchResult FindGapsInHierarchy(HashSet<string> knownIds)
    {
        return FindGapsInHierarchy(knownIds, knownIds);
    }

    /// <summary>
    ///     Like <see cref="FindGapsInHierarchy(HashSet{string})" />, but only walks the hierarchy from
    ///     <paramref name="idsToComplete" /> - typically the handful of elements just added - instead of
    ///     from every id in <paramref name="knownIds" />. Elements already fully connected to the rest of
    ///     <paramref name="knownIds" /> contribute nothing new anyway, so re-walking their root path on
    ///     every call is wasted work; this matters once <paramref name="knownIds" /> is "the whole
    ///     canvas" (as when this runs automatically on every insert), where that waste would otherwise
    ///     scale with canvas size on every single call.
    /// </summary>
    public SearchResult FindGapsInHierarchy(HashSet<string> idsToComplete, HashSet<string> knownIds)
    {
        if (_codeGraph is null)
        {
            return new SearchResult([], []);
        }

        var newElements = FillGapsInHierarchy(idsToComplete, knownIds);

        var elements = newElements.Select(p => _codeGraph.Nodes[p]).ToHashSet();
        return new SearchResult(elements, []);
    }


    private HashSet<string> FillGapsInHierarchy(HashSet<string> idsToComplete, HashSet<string> knownIds)
    {
        var added = new HashSet<string>();

        if (_codeGraph is null)
        {
            return added;
        }

        foreach (var id in idsToComplete)
        {
            if (!_codeGraph.Nodes.TryGetValue(id, out var current))
            {
                continue; // Skip invalid Id
            }

            var fromRootToCurrent = current.GetPathToRoot(false).ToList();
            var addFromHere = false;
            foreach (var parent in fromRootToCurrent)
            {
                if (addFromHere)
                {
                    added.Add(parent.Id);
                    continue;
                }

                if (knownIds.Contains(parent.Id))
                {
                    // Found a parent, all elements from here down to current need to be present.
                    addFromHere = true;
                }
            }
        }

        return added;
    }


    /// <summary>
    ///     Returns the classes that cannot be the source of an implicit, "this" or "base" call
    ///     reaching a method of the given container: the side branches of its class hierarchy.
    /// </summary>
    private HashSet<CodeElement> GetForbiddenCallSourcesInHierarchy(CodeElement container)
    {
        if (_codeGraph is null)
        {
            return [];
        }

        var baseClasses = GetBaseTypesRecursive(container);

        // Non instance calls may originate from these classes.
        var allowedHierarchy = baseClasses
            .Union(GetDerivedTypesRecursive(container))
            .Union([container])
            .ToHashSet();

        // Side hierarchies originating from a shared base class.
        var expandedBaseClasses = new HashSet<CodeElement>();
        foreach (var baseClass in baseClasses)
        {
            expandedBaseClasses.UnionWith(CollectFullInheritanceTree(baseClass).Types);
        }

        // The inheritance tree also contains the interfaces of the base classes.
        // They must not be forbidden: an implicit call from a default interface method
        // can dispatch to any implementing class, including the followed hierarchy branch.
        var forbiddenHierarchy = expandedBaseClasses
            .Where(e => e.ElementType is CodeElementType.Class or CodeElementType.Struct or CodeElementType.Record)
            .Except(allowedHierarchy)
            .ToHashSet();
        return forbiddenHierarchy;
    }

    private HashSet<CodeElement> GetDerivedTypesRecursive(CodeElement? element, bool includeInterfaces = false)
    {
        if (_codeGraph is null || element is null)
        {
            return [];
        }

        var derivedTypes = new HashSet<CodeElement>();
        var queue = new Queue<CodeElement>();
        queue.Enqueue(element);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();

            var specializations = GetIncomingRelationships(current.Id)
                .Where(r =>
                    (r.Type == RelationshipType.Inherits || includeInterfaces && r.Type == RelationshipType.Implements) &&
                    _codeGraph.Nodes.TryGetValue(r.SourceId, out var src) &&
                    src.ElementType is CodeElementType.Class or CodeElementType.Interface or CodeElementType.Struct or CodeElementType.Record);

            foreach (var relation in specializations)
            {
                var derivedType = _codeGraph.Nodes[relation.SourceId];

                // Only enqueue an element we have not visited yet.
                if (derivedTypes.Add(derivedType))
                {
                    queue.Enqueue(derivedType);
                }
            }
        }

        return derivedTypes;
    }

    /// <summary>
    ///     The given element is not included in the result.
    /// </summary>
    private HashSet<CodeElement> GetBaseTypesRecursive(CodeElement? element, bool includeInterfaces = false)
    {
        if (_codeGraph is null || element is null)
        {
            return [];
        }

        var baseTypes = new HashSet<CodeElement>();
        var queue = new Queue<CodeElement>();
        queue.Enqueue(element);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();

            var targets = current.Relationships
                .Where(d => d.SourceId == current.Id &&
                            (d.Type == RelationshipType.Inherits || includeInterfaces && d.Type == RelationshipType.Implements))
                .Select(m => _codeGraph.Nodes[m.TargetId]);

            // The parser models interface-to-interface inheritance as Implements; Inherits comes
            // only from a type's BaseType, and C# allows a single base class.

            foreach (var baseType in targets)
            {
                if (baseTypes.Add(baseType))
                {
                    queue.Enqueue(baseType);
                }
            }
        }

        return baseTypes;
    }

    public static CodeElement? GetMethodContainer(CodeElement method)
    {
        var element = method;
        while (element.ElementType is not (CodeElementType.Class or CodeElementType.Struct or CodeElementType.Interface or CodeElementType.Record))
        {
            if (element.Parent is null)
            {
                return null; // No container found
            }

            element = element.Parent;
        }

        return element;
    }
}

public readonly record struct MissingEdgeCount(int Incoming, int Outgoing);

public readonly record struct RelationshipTypeCount(
    RelationshipType Type,
    int Total,
    int Missing);

public sealed record DirectionalRelationshipSummary(
    int Total,
    int Missing,
    IReadOnlyList<RelationshipTypeCount> ByType);

public sealed class SearchResult
{
    public SearchResult(IEnumerable<CodeElement> elements, IEnumerable<Relationship> relationships)
    {
        // Ensure query is executed only once
        Elements = elements.ToList();
        Relationships = relationships.ToList();
    }

    public IReadOnlyList<CodeElement> Elements { get; }
    public IReadOnlyList<Relationship> Relationships { get; }
}