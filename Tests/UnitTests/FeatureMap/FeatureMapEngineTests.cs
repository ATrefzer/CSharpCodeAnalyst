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
        Assert.That(sameHopEdge.Category, Is.EqualTo(FeatureMapEdgeCategory.SameHop));
        Assert.That(sameHopEdge.ArrowPointsToFrom, Is.False);

        var forwardEdge = spotlight.SubwayEdges.Single(e => e.FromId == svc.Id && e.ToId == leaf.Id);
        Assert.That(forwardEdge.Category, Is.EqualTo(FeatureMapEdgeCategory.Forward));

        var backwardEdge = spotlight.SubwayEdges.Single(e => e.FromId == leaf.Id && e.ToId == start.Id);
        Assert.That(backwardEdge.Category, Is.EqualTo(FeatureMapEdgeCategory.Backward));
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
        Assert.That(edge.Category, Is.EqualTo(FeatureMapEdgeCategory.Forward));
        Assert.That(edge.ArrowPointsToFrom, Is.True, "Arrow must point back from consumer to provider");
    }

    [Test]
    public void ComputeSpotlight_ShowFlow_InvertsImplementsWithoutDuplicateBackEdgeOrFalseCycle()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Core", asm);
        var caller = _graph.CreateClass("MainViewModel", ns);
        var iface = _graph.CreateInterface("IGlobalCommand", ns);
        var impl = _graph.CreateClass("GlobalCommand", ns);

        Rel(caller, iface, RelationshipType.Uses);
        Rel(impl, iface, RelationshipType.Implements);

        var engine = FeatureMapModelBuilder.BuildEngine(_graph);

        // Flow ON: Implements is inverted in place (IGlobalCommand -> GlobalCommand), zero red back-edge!
        var flowSpotlight = engine.ComputeSpotlight(new FeatureMapQuery(caller.Id, FeatureMapDirection.Outgoing, MaxHops: 3, ShowFlow: true));
        Assert.That(flowSpotlight, Is.Not.Null);
        Assert.That(flowSpotlight!.PrimaryDistances[iface.Id], Is.EqualTo(1));
        Assert.That(flowSpotlight.PrimaryDistances[impl.Id], Is.EqualTo(2));
        Assert.That(flowSpotlight.CycleTypeIds, Is.Empty);

        var betweenIfaceAndImpl = flowSpotlight.SubwayEdges
            .Where(e => (e.FromId == iface.Id && e.ToId == impl.Id) || (e.FromId == impl.Id && e.ToId == iface.Id))
            .ToList();
        Assert.That(betweenIfaceAndImpl, Has.Count.EqualTo(1), "Must produce exactly one inverted Flow edge, no duplicate back-edge");
        Assert.That(betweenIfaceAndImpl[0].FromId, Is.EqualTo(iface.Id));
        Assert.That(betweenIfaceAndImpl[0].ToId, Is.EqualTo(impl.Id));
        Assert.That(betweenIfaceAndImpl[0].IsInvertedFlow, Is.True);
        Assert.That(betweenIfaceAndImpl[0].Category, Is.EqualTo(FeatureMapEdgeCategory.Forward));

        // Flow ON from Interface itself: must NOT flag implementation as a cycle!
        var ifaceSpotlight = engine.ComputeSpotlight(new FeatureMapQuery(iface.Id, FeatureMapDirection.Outgoing, MaxHops: 2, ShowFlow: true));
        Assert.That(ifaceSpotlight!.CycleTypeIds, Is.Empty);

        // Flow ON in Incoming mode from Implementation: reaches Interface (Hop 1) and Caller (Hop 2)!
        var incomingFlow = engine.ComputeSpotlight(new FeatureMapQuery(impl.Id, FeatureMapDirection.Incoming, MaxHops: 3, ShowFlow: true));
        Assert.That(incomingFlow!.PrimaryDistances[iface.Id], Is.EqualTo(1));
        Assert.That(incomingFlow.PrimaryDistances[caller.Id], Is.EqualTo(2));

        // Flow OFF: compile-time direction preserved -> outgoing from caller stops at interface!
        var staticSpotlight = engine.ComputeSpotlight(new FeatureMapQuery(caller.Id, FeatureMapDirection.Outgoing, MaxHops: 3, ShowFlow: false));
        Assert.That(staticSpotlight!.PrimaryDistances.ContainsKey(iface.Id), Is.True);
        Assert.That(staticSpotlight.PrimaryDistances.ContainsKey(impl.Id), Is.False);
    }

    [Test]
    public void GetEdgeRelationships_ReturnsUnderlyingMemberRelationshipsForNormalAndInvertedFlowEdges()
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

        var normalRels = engine.GetEdgeRelationships(caller.Id, iface.Id, isInvertedFlow: false, showFlow: true);
        Assert.That(normalRels, Has.Count.EqualTo(2));

        var invertedRels = engine.GetEdgeRelationships(iface.Id, impl.Id, isInvertedFlow: true, showFlow: true);
        Assert.That(invertedRels, Has.Count.EqualTo(1));
        Assert.That(invertedRels[0].Type, Is.EqualTo(RelationshipType.Implements));

        // Each projection answers only for its own edges: the compile-time edge exists in the static
        // projection only, the inverted-flow edge in the Flow projection only.
        Assert.That(engine.GetEdgeRelationships(impl.Id, iface.Id, isInvertedFlow: false, showFlow: false), Has.Count.EqualTo(1));
        Assert.That(engine.GetEdgeRelationships(impl.Id, iface.Id, isInvertedFlow: false, showFlow: true), Is.Empty);
        Assert.That(engine.GetEdgeRelationships(iface.Id, impl.Id, isInvertedFlow: true, showFlow: false), Is.Empty);
    }

    [Test]
    public void GetTraceNeighbors_SeparatesInvertedFlowNormalAndUtilities()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Core", asm);
        var iface = _graph.CreateInterface("IService", ns);
        var impl = _graph.CreateClass("ServiceImpl", ns);
        var helper = _graph.CreateClass("Dto", ns);

        Rel(impl, iface, RelationshipType.Implements);
        Rel(iface, helper, RelationshipType.Uses);

        var engine = FeatureMapModelBuilder.BuildEngine(_graph);
        var query = new FeatureMapQuery(iface.Id, FeatureMapDirection.Outgoing, ShowFlow: true);
        var neighbors = engine.GetTraceNeighbors([iface.Id], query);

        Assert.That(neighbors.InvertedFlow.Select(b => b.TypeId), Is.EquivalentTo(new[] { impl.Id }));
        Assert.That(neighbors.InvertedFlow[0].Links.Select(l => l.FromId), Is.EquivalentTo(new[] { iface.Id }));
        Assert.That(neighbors.Normal.Select(n => n.TypeId), Is.EquivalentTo(new[] { helper.Id }));
        Assert.That(neighbors.Normal[0].Links.Select(l => l.FromId), Is.EquivalentTo(new[] { iface.Id }));
    }

    [Test]
    public void GetTraceNeighbors_MultipleSources_KeepsKindsAndWeightPerSource()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Core", asm);
        var left = _graph.CreateClass("Left", ns);
        var leftM1 = _graph.CreateMethod("Left.A", left);
        var leftM2 = _graph.CreateMethod("Left.B", left);
        var right = _graph.CreateClass("Right", ns);
        var target = _graph.CreateClass("Target", ns);

        Rel(leftM1, target, RelationshipType.Calls);
        Rel(leftM2, target, RelationshipType.Calls);
        Rel(right, target, RelationshipType.Uses);

        var engine = FeatureMapModelBuilder.BuildEngine(_graph);
        var neighbors = engine.GetTraceNeighbors([left.Id, right.Id], new FeatureMapQuery(left.Id, ShowFlow: false));

        var item = neighbors.Normal.Single();
        Assert.That(item.Weight, Is.EqualTo(3), "Row badge sums all incoming links");
        Assert.That(item.Kinds, Is.EqualTo(new[] { "Calls", "Uses" }));

        var fromLeft = item.Links.Single(l => l.FromId == left.Id);
        Assert.That(fromLeft.Weight, Is.EqualTo(2));
        Assert.That(fromLeft.Kinds, Is.EqualTo(new[] { "Calls" }));

        var fromRight = item.Links.Single(l => l.FromId == right.Id);
        Assert.That(fromRight.Weight, Is.EqualTo(1));
        Assert.That(fromRight.Kinds, Is.EqualTo(new[] { "Uses" }));
    }

    [Test]
    public void ComputeSpotlight_RespectsHopLimitUnlessUnlimited()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Chain", asm);
        var a = _graph.CreateClass("A", ns);
        var b = _graph.CreateClass("B", ns);
        var c = _graph.CreateClass("C", ns);
        var d = _graph.CreateClass("D", ns);

        Rel(a, b, RelationshipType.Calls);
        Rel(b, c, RelationshipType.Calls);
        Rel(c, d, RelationshipType.Calls);

        var engine = FeatureMapModelBuilder.BuildEngine(_graph);

        var limited = engine.ComputeSpotlight(new FeatureMapQuery(a.Id, MaxHops: 2))!;
        Assert.That(limited.PrimaryDistances.Keys, Is.EquivalentTo(new[] { a.Id, b.Id, c.Id }));

        var unlimited = engine.ComputeSpotlight(new FeatureMapQuery(a.Id, MaxHops: 2, UnlimitedHops: true))!;
        Assert.That(unlimited.PrimaryDistances[d.Id], Is.EqualTo(3));

        var path = unlimited.ParentSteps[d.Id];
        Assert.That(path.FromId, Is.EqualTo(c.Id));
        Assert.That(path.Direction, Is.EqualTo(FeatureMapDirection.Outgoing));
    }

    [Test]
    public void ComputeSpotlight_MutedTypeBlocksTraversalButNeverTheStart()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Chain", asm);
        var a = _graph.CreateClass("A", ns);
        var b = _graph.CreateClass("B", ns);
        var c = _graph.CreateClass("C", ns);

        Rel(a, b, RelationshipType.Calls);
        Rel(b, c, RelationshipType.Calls);

        var engine = FeatureMapModelBuilder.BuildEngine(_graph);

        var muted = engine.ComputeSpotlight(new FeatureMapQuery(a.Id, MutedTypeIds: new HashSet<string> { b.Id }))!;
        Assert.That(muted.PrimaryDistances.Keys, Is.EquivalentTo(new[] { a.Id }));

        var startMuted = engine.ComputeSpotlight(new FeatureMapQuery(a.Id, MutedTypeIds: new HashSet<string> { a.Id }))!;
        Assert.That(startMuted.PrimaryDistances.Keys, Is.EquivalentTo(new[] { a.Id, b.Id, c.Id }));
    }

    [Test]
    public void ComputeSpotlight_FoldedUtilityStopsTraversalAndIsReportedAsHit()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Core", asm);
        var logger = _graph.CreateClass("Logger", ns);
        var sink = _graph.CreateClass("LogSink", ns);
        var consumers = Enumerable.Range(0, 15).Select(i => _graph.CreateClass($"Consumer{i}", ns)).ToList();

        foreach (var consumer in consumers)
        {
            Rel(consumer, logger, RelationshipType.Calls);
        }

        Rel(logger, sink, RelationshipType.Calls);

        var engine = FeatureMapModelBuilder.BuildEngine(_graph);
        Assert.That(engine.Model.Types.Single(t => t.Id == logger.Id).IsUtility, Is.True);

        var folded = engine.ComputeSpotlight(new FeatureMapQuery(consumers[0].Id, FoldUtilities: true))!;
        Assert.That(folded.PrimaryDistances.Keys, Is.EquivalentTo(new[] { consumers[0].Id }));
        Assert.That(folded.FoldedUtilityHits.Select(h => h.Id), Is.EquivalentTo(new[] { logger.Id }));

        var unfolded = engine.ComputeSpotlight(new FeatureMapQuery(consumers[0].Id, FoldUtilities: false))!;
        Assert.That(unfolded.PrimaryDistances[logger.Id], Is.EqualTo(1));
        Assert.That(unfolded.PrimaryDistances[sink.Id], Is.EqualTo(2));
        Assert.That(unfolded.FoldedUtilityHits, Is.Empty);

        // A utility chosen as start is explored normally.
        var fromUtility = engine.ComputeSpotlight(new FeatureMapQuery(logger.Id, FoldUtilities: true))!;
        Assert.That(fromUtility.PrimaryDistances[sink.Id], Is.EqualTo(1));
    }

    [Test]
    public void GetTraceNeighbors_FoldedUtilityOverInvertedFlow_GoesToUtilitiesBucket()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Core", asm);
        var utilIface = _graph.CreateInterface("IMessage", ns);
        var impl = _graph.CreateClass("OrderCreated", ns);
        var consumers = Enumerable.Range(0, 15).Select(i => _graph.CreateClass($"Consumer{i}", ns)).ToList();

        foreach (var consumer in consumers)
        {
            Rel(consumer, utilIface, RelationshipType.Uses);
        }

        Rel(impl, utilIface, RelationshipType.Implements);

        var engine = FeatureMapModelBuilder.BuildEngine(_graph);
        Assert.That(engine.Model.Types.Single(t => t.Id == utilIface.Id).IsUtility, Is.True);

        var folded = engine.GetTraceNeighbors([impl.Id], new FeatureMapQuery(impl.Id, FeatureMapDirection.Incoming, ShowFlow: true, FoldUtilities: true));
        Assert.That(folded.Utilities.Select(u => u.TypeId), Is.EquivalentTo(new[] { utilIface.Id }));
        Assert.That(folded.InvertedFlow, Is.Empty);

        var unfolded = engine.GetTraceNeighbors([impl.Id], new FeatureMapQuery(impl.Id, FeatureMapDirection.Incoming, ShowFlow: true, FoldUtilities: false));
        Assert.That(unfolded.InvertedFlow.Select(u => u.TypeId), Is.EquivalentTo(new[] { utilIface.Id }));
        Assert.That(unfolded.Utilities, Is.Empty);
    }

    [Test]
    public void GetTraceNeighbors_UtilityReachedOverMixedNormalAndInvertedFlow_PreservesPerLinkFlag()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Core", asm);
        var utilIface = _graph.CreateInterface("IMessage", ns);
        var impl = _graph.CreateClass("OrderCreated", ns);
        var dto = _graph.CreateClass("PayloadDto", ns);
        var consumers = Enumerable.Range(0, 15).Select(i => _graph.CreateClass($"Consumer{i}", ns)).ToList();

        foreach (var consumer in consumers)
        {
            Rel(consumer, utilIface, RelationshipType.Uses);
        }

        Rel(impl, utilIface, RelationshipType.Implements);
        Rel(utilIface, dto, RelationshipType.Uses);

        var engine = FeatureMapModelBuilder.BuildEngine(_graph);
        Assert.That(engine.Model.Types.Single(t => t.Id == utilIface.Id).IsUtility, Is.True);

        var neighbors = engine.GetTraceNeighbors(
            [impl.Id, dto.Id],
            new FeatureMapQuery(impl.Id, FeatureMapDirection.Incoming, ShowFlow: true, FoldUtilities: true));

        var utilItem = neighbors.Utilities.Single();
        Assert.That(utilItem.TypeId, Is.EqualTo(utilIface.Id));
        Assert.That(utilItem.IsInvertedFlow, Is.False, "Mixed links must not render as pure inverted-flow");
        Assert.That(utilItem.Kinds, Is.EqualTo(new[] { "Implements", "Uses" }));

        var fromImpl = utilItem.Links.Single(l => l.FromId == impl.Id);
        Assert.That(fromImpl.IsInvertedFlow, Is.True);
        Assert.That(fromImpl.Kinds, Is.EqualTo(new[] { "Implements" }));

        var fromDto = utilItem.Links.Single(l => l.FromId == dto.Id);
        Assert.That(fromDto.IsInvertedFlow, Is.False);
        Assert.That(fromDto.Kinds, Is.EqualTo(new[] { "Uses" }));
    }

    [Test]
    public void ComputeSpotlight_CycleIdsAreLimitedToTheHopWindow()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Ring", asm);
        var a = _graph.CreateClass("A", ns);
        var b = _graph.CreateClass("B", ns);
        var c = _graph.CreateClass("C", ns);

        // A -> B -> C -> A: every type is on a cycle through A, but closing it takes three hops.
        Rel(a, b, RelationshipType.Calls);
        Rel(b, c, RelationshipType.Calls);
        Rel(c, a, RelationshipType.Calls);

        var engine = FeatureMapModelBuilder.BuildEngine(_graph);

        var full = engine.ComputeSpotlight(new FeatureMapQuery(a.Id, MaxHops: 3))!;
        Assert.That(full.CycleTypeIds, Is.EquivalentTo(new[] { b.Id, c.Id }));

        // With one hop, B is reached but A is not reached back from B within the window.
        var narrow = engine.ComputeSpotlight(new FeatureMapQuery(a.Id, MaxHops: 1))!;
        Assert.That(narrow.CycleTypeIds, Is.Empty);
    }
}
