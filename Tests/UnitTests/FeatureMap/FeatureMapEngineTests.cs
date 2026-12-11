using CodeParserTests.Helper;
using CSharpCodeAnalyst.CodeGraph.Algorithms.FeatureMap;
using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CodeParserTests.UnitTests.FeatureMap;

[TestFixture]
public class FeatureMapEngineTests
{
    private TestCodeGraph _graph = null!;

    [SetUp]
    public void SetUp()
    {
        _graph = new TestCodeGraph();
    }

    private static void Rel(CodeElement source, CodeElement target, RelationshipType type)
    {
        source.Relationships.Add(new Relationship(source.Id, target.Id, type));
    }

    [Test]
    public void Build_DeduplicatesMatchingAssemblyAndRootNamespaceInFullName()
    {
        var asm = _graph.CreateAssembly("CSharpCodeAnalyst");
        var ns = _graph.CreateNamespace("CSharpCodeAnalyst.Shared.Messages", asm);
        var cls = _graph.CreateClass("RelationshipsDeleted", ns);

        var model = FeatureMapModelBuilder.Build(_graph);
        var type = model.Types.Single(t => t.Id == cls.Id);

        Assert.That(type.FullName, Is.EqualTo("CSharpCodeAnalyst.Shared.Messages.RelationshipsDeleted"));
        Assert.That(type.ColorHex, Is.EqualTo("#FFD700"));
    }

    [Test]
    public void Build_UtilityThreshold_BumpsPastTiesSoOrdinaryTypesAreNotFlooded()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Core", asm);

        // 20 types where 10 of them tie at Fan-In = 6, plus 1 true hub with Fan-In = 18.
        var hub = _graph.CreateClass("Hub", ns);
        var tiedTargets = Enumerable.Range(0, 10).Select(i => _graph.CreateClass($"Tied{i}", ns)).ToList();
        var callers = Enumerable.Range(0, 18).Select(i => _graph.CreateClass($"Caller{i}", ns)).ToList();

        foreach (var caller in callers)
        {
            Rel(caller, hub, RelationshipType.Uses);
        }

        foreach (var target in tiedTargets)
        {
            for (var i = 0; i < 6; i++)
            {
                Rel(callers[i], target, RelationshipType.Uses);
            }
        }

        var model = FeatureMapModelBuilder.Build(_graph);

        Assert.That(model.Types.Single(t => t.Id == hub.Id).IsUtility, Is.True);
        Assert.That(model.UtilityCount, Is.EqualTo(1), "Ties at Fan-In 6 must not push > 6% of types into utilities");
    }

    [Test]
    public void ComputeSpotlight_ClassifiesForwardSameHopAndBackwardSubwayEdges()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Feat", asm);
        var start = _graph.CreateClass("TreeViewModel", ns);
        var svc = _graph.CreateClass("RefactoringService", ns);
        var msg = _graph.CreateClass("RelationshipsDeleted", ns);
        var leaf = _graph.CreateClass("Store", ns);

        Rel(start, svc, RelationshipType.Calls);
        Rel(start, msg, RelationshipType.Uses);
        Rel(svc, msg, RelationshipType.Creates); // Same-hop peer edge (Hop 1 -> Hop 1)
        Rel(svc, leaf, RelationshipType.Calls);  // Forward (Hop 1 -> Hop 2)
        Rel(leaf, start, RelationshipType.Uses); // True backward / cycle edge (Hop 2 -> Hop 0)

        var engine = FeatureMapModelBuilder.BuildEngine(_graph);
        var spotlight = engine.ComputeSpotlight(new FeatureMapQuery(start.Id, FeatureMapDirection.Outgoing, MaxHops: 3));

        Assert.That(spotlight, Is.Not.Null);
        Assert.That(spotlight!.PrimaryDistances[start.Id], Is.EqualTo(0));
        Assert.That(spotlight.PrimaryDistances[svc.Id], Is.EqualTo(1));
        Assert.That(spotlight.PrimaryDistances[msg.Id], Is.EqualTo(1));
        Assert.That(spotlight.PrimaryDistances[leaf.Id], Is.EqualTo(2));

        var sameHopEdge = spotlight.SubwayEdges.Single(e => e.FromId == svc.Id && e.ToId == msg.Id);
        Assert.That(sameHopEdge.Category, Is.EqualTo("sameHop"));
        Assert.That(sameHopEdge.ArrowPointsToFrom, Is.False);

        var forwardEdge = spotlight.SubwayEdges.Single(e => e.FromId == svc.Id && e.ToId == leaf.Id);
        Assert.That(forwardEdge.Category, Is.EqualTo("forward"));

        var backwardEdge = spotlight.SubwayEdges.Single(e => e.FromId == leaf.Id && e.ToId == start.Id);
        Assert.That(backwardEdge.Category, Is.EqualTo("backward"));
        Assert.That(spotlight.CycleTypeIds, Contains.Item(svc.Id));
        Assert.That(spotlight.CycleTypeIds, Contains.Item(leaf.Id));
    }

    [Test]
    public void ComputeSpotlight_IncomingMode_ReversesArrowToMatchRealDependencyDirection()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Core", asm);
        var provider = _graph.CreateClass("Repository", ns);
        var consumer = _graph.CreateClass("Service", ns);

        Rel(consumer, provider, RelationshipType.Calls);

        var engine = FeatureMapModelBuilder.BuildEngine(_graph);
        var spotlight = engine.ComputeSpotlight(new FeatureMapQuery(provider.Id, FeatureMapDirection.Incoming, MaxHops: 2));

        Assert.That(spotlight, Is.Not.Null);
        Assert.That(spotlight!.PrimaryDistances[provider.Id], Is.EqualTo(0));
        Assert.That(spotlight.PrimaryDistances[consumer.Id], Is.EqualTo(1));

        var edge = spotlight.SubwayEdges.Single();
        Assert.That(edge.FromId, Is.EqualTo(provider.Id));
        Assert.That(edge.ToId, Is.EqualTo(consumer.Id));
        Assert.That(edge.DependencySourceId, Is.EqualTo(consumer.Id));
        Assert.That(edge.DependencyTargetId, Is.EqualTo(provider.Id));
        Assert.That(edge.Category, Is.EqualTo("forward"));
        Assert.That(edge.ArrowPointsToFrom, Is.True, "Arrow must point back from consumer to provider");
    }

    [Test]
    public void ComputeSpotlight_BothMode_DistinguishesNormalIncomingCallerFromCycleBackEdge()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Core", asm);
        var start = _graph.CreateClass("Center", ns);
        var caller = _graph.CreateClass("PureCaller", ns);
        var cyclic = _graph.CreateClass("CyclicPeer", ns);

        Rel(caller, start, RelationshipType.Calls); // pure incoming caller -> NOT a cycle
        Rel(start, cyclic, RelationshipType.Calls); // outgoing
        Rel(cyclic, start, RelationshipType.Calls); // return edge -> real cycle!

        var engine = FeatureMapModelBuilder.BuildEngine(_graph);
        var spotlight = engine.ComputeSpotlight(new FeatureMapQuery(start.Id, FeatureMapDirection.Both, MaxHops: 2));

        Assert.That(spotlight, Is.Not.Null);

        var callerEdge = spotlight!.SubwayEdges.Single(e => e.DependencySourceId == caller.Id && e.DependencyTargetId == start.Id);
        Assert.That(callerEdge.Category, Is.EqualTo("forward"), "Pure incoming caller must not be flagged as a red back-edge");
        Assert.That(callerEdge.ArrowPointsToFrom, Is.True);

        var cycleReturnEdge = spotlight.SubwayEdges.Single(e => e.DependencySourceId == cyclic.Id && e.DependencyTargetId == start.Id);
        Assert.That(cycleReturnEdge.Category, Is.EqualTo("backward"), "Cycle return edge must be flagged as backward");
    }

    [Test]
    public void GetEdgeRelationships_ReturnsUnderlyingMemberRelationshipsForNormalAndBridgeEdges()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Core", asm);
        var caller = _graph.CreateClass("Controller", ns);
        var callerM = _graph.CreateMethod("Controller.Post", caller);
        var iface = _graph.CreateInterface("IOrderService", ns);
        var ifaceM = _graph.CreateMethod("IOrderService.Save", iface);
        var impl = _graph.CreateClass("OrderService", ns);

        Rel(callerM, ifaceM, RelationshipType.Calls);
        Rel(caller, iface, RelationshipType.Uses);
        Rel(impl, iface, RelationshipType.Implements);

        var engine = FeatureMapModelBuilder.BuildEngine(_graph);

        var normalRels = engine.GetEdgeRelationships(caller.Id, iface.Id, isBridge: false);
        Assert.That(normalRels, Has.Count.EqualTo(2));

        var bridgeRels = engine.GetEdgeRelationships(iface.Id, impl.Id, isBridge: true);
        Assert.That(bridgeRels, Has.Count.EqualTo(1));
        Assert.That(bridgeRels[0].Type, Is.EqualTo(RelationshipType.Implements));
    }

    [Test]
    public void GetTraceNeighbors_SeparatesBridgesNormalAndUtilities()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Core", asm);
        var iface = _graph.CreateInterface("IService", ns);
        var impl = _graph.CreateClass("ServiceImpl", ns);
        var helper = _graph.CreateClass("Dto", ns);

        Rel(impl, iface, RelationshipType.Implements);
        Rel(iface, helper, RelationshipType.Uses);

        var engine = FeatureMapModelBuilder.BuildEngine(_graph);
        var query = new FeatureMapQuery(iface.Id, FeatureMapDirection.Outgoing, UseInterfaceBridge: true);
        var neighbors = engine.GetTraceNeighbors([iface.Id], query);

        Assert.That(neighbors.Bridges.Select(b => b.TypeId), Is.EquivalentTo(new[] { impl.Id }));
        Assert.That(neighbors.Normal.Select(n => n.TypeId), Is.EquivalentTo(new[] { helper.Id }));
    }
}
