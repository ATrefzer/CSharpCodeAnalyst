using CodeParserTests.Helper;
using CSharpCodeAnalyst.CodeGraph.Algorithms.FeatureMap;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.CodeGraph.Metrics;

namespace CodeParserTests.UnitTests.FeatureMap;

[TestFixture]
public class FeatureMapModelBuilderTests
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
    public void Build_EmptyGraph_ReturnsEmptyModel()
    {
        var model = FeatureMapModelBuilder.Build(_graph);

        Assert.That(model.Types, Is.Empty);
        Assert.That(model.HasLocMetrics, Is.False);
        Assert.That(model.DefaultUtilityFanInThreshold, Is.EqualTo(int.MaxValue));
    }

    [Test]
    public void Build_LiftsMemberDependencies_DeduplicatesAndCountsWeightAndKinds()
    {
        var asm = _graph.CreateAssembly("MyApp");
        var ns = _graph.CreateNamespace("MyApp.Features", asm);
        var a = _graph.CreateClass("OrderViewModel", ns);
        var aM1 = _graph.CreateMethod("Save", a);
        var aM2 = _graph.CreateMethod("Load", a);
        var b = _graph.CreateClass("OrderService", ns);
        var bM1 = _graph.CreateMethod("Persist", b);

        Rel(aM1, bM1, RelationshipType.Calls);
        Rel(aM2, b, RelationshipType.Uses);
        Rel(aM1, aM2, RelationshipType.Calls); // self edge -> ignored
        Rel(aM2, bM1, RelationshipType.Handles); // non-dependency -> ignored

        var engine = FeatureMapModelBuilder.BuildEngine(_graph);
        var model = engine.Model;

        Assert.That(model.Types, Has.Count.EqualTo(2));
        Assert.That(engine.GetEdgeRelationships(a.Id, b.Id, isInvertedFlow: false, showFlow: false), Has.Count.EqualTo(2));

        var neighbors = engine.GetTraceNeighbors([a.Id], new FeatureMapQuery(a.Id, ShowFlow: false));
        var edge = neighbors.Normal.Single();
        Assert.That(edge.TypeId, Is.EqualTo(b.Id));
        Assert.That(edge.Weight, Is.EqualTo(2));
        Assert.That(edge.Kinds, Is.EqualTo(new[] { "Calls", "Uses" }), "Most informative kind first");

        var vmInfo = model.Types.Single(t => t.Id == a.Id);
        var svcInfo = model.Types.Single(t => t.Id == b.Id);
        Assert.That(vmInfo.FanOut, Is.EqualTo(1));
        Assert.That(vmInfo.FanIn, Is.EqualTo(0));
        Assert.That(svcInfo.FanIn, Is.EqualTo(1));
        Assert.That(svcInfo.FanOut, Is.EqualTo(0));
        Assert.That(vmInfo.NamespaceName, Is.EqualTo("MyApp.Features"));
    }

    [Test]
    public void Flow_InvertsTypeAndMemberImplementsIntoInvertedFlowEdges()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Services", asm);
        var iface = _graph.CreateInterface("IOrderService", ns);
        var ifaceMethod = _graph.CreateMethod("IOrderService.Execute", iface);
        var impl1 = _graph.CreateClass("OrderService", ns);
        var impl2 = _graph.CreateClass("MockOrderService", ns);
        var impl2Method = _graph.CreateMethod("MockOrderService.Execute", impl2);

        Rel(impl1, iface, RelationshipType.Implements);
        Rel(impl2Method, ifaceMethod, RelationshipType.Implements);

        var engine = FeatureMapModelBuilder.BuildEngine(_graph);
        var neighbors = engine.GetTraceNeighbors([iface.Id], new FeatureMapQuery(iface.Id, ShowFlow: true));

        Assert.That(neighbors.InvertedFlow.Select(b => b.TypeId), Is.EquivalentTo(new[] { impl1.Id, impl2.Id }));
        Assert.That(neighbors.Normal, Is.Empty);
    }

    [Test]
    public void Build_ExcludesExternalTypesAndRelationships()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Core", asm);
        var internalClass = _graph.CreateClass("Worker", ns);
        var externalClass = new CodeElement("ext_1", CodeElementType.Class, "List", "System.Collections.List", null)
        {
            IsExternal = true
        };
        _graph.Nodes[externalClass.Id] = externalClass;

        Rel(internalClass, externalClass, RelationshipType.Uses);

        var model = FeatureMapModelBuilder.Build(_graph);

        Assert.That(model.Types, Has.Count.EqualTo(1));
        Assert.That(model.Types[0].Id, Is.EqualTo(internalClass.Id));
        Assert.That(model.Types[0].FanOut, Is.EqualTo(0));
    }

    [Test]
    public void Build_AggregatesOwnMemberLocWithoutDoubleCountingNestedTypes()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Domain", asm);
        var outer = _graph.CreateClass("Outer", ns);
        var outerMethod = _graph.CreateMethod("Run", outer);
        var nested = _graph.CreateClass("Inner", outer);
        var nestedMethod = _graph.CreateMethod("Help", nested);

        var metrics = new MetricStore();
        metrics.Add(outerMethod.Id, new MemberMetrics { CodeLines = 30 });
        metrics.Add(nestedMethod.Id, new MemberMetrics { CodeLines = 12 });

        var model = FeatureMapModelBuilder.Build(_graph, metrics);

        Assert.That(model.HasLocMetrics, Is.True);
        var outerInfo = model.Types.Single(t => t.Id == outer.Id);
        var innerInfo = model.Types.Single(t => t.Id == nested.Id);

        Assert.That(outerInfo.LinesOfCode, Is.EqualTo(30));
        Assert.That(outerInfo.MemberCount, Is.EqualTo(1));
        Assert.That(innerInfo.LinesOfCode, Is.EqualTo(12));
        Assert.That(innerInfo.MemberCount, Is.EqualTo(1));
    }

    [Test]
    public void Build_MarksHighFanInTypeAsUtility_WhenGraphIsLargeEnough()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Common", asm);
        var logger = _graph.CreateInterface("ILogger", ns);

        for (var i = 0; i < 15; i++)
        {
            var consumer = _graph.CreateClass($"Consumer{i}", ns);
            Rel(consumer, logger, RelationshipType.Uses);
        }

        var model = FeatureMapModelBuilder.Build(_graph);

        var loggerInfo = model.Types.Single(t => t.Id == logger.Id);
        Assert.That(loggerInfo.FanIn, Is.EqualTo(15));
        Assert.That(loggerInfo.IsUtility, Is.True);
        Assert.That(model.Types.Count(t => t.IsUtility), Is.EqualTo(1));
    }

    [Test]
    public void ResolveContainingInternalTypeId_HandlesMembersTypesAndContainers()
    {
        var asm = _graph.CreateAssembly("App");
        var ns = _graph.CreateNamespace("Ui", asm);
        var cls = _graph.CreateClass("OrderDialog", ns);
        var method = _graph.CreateMethod("OnSave", cls);

        Assert.That(FeatureMapModelBuilder.ResolveContainingInternalTypeId(_graph, method.Id), Is.EqualTo(cls.Id));
        Assert.That(FeatureMapModelBuilder.ResolveContainingInternalTypeId(_graph, cls.Id), Is.EqualTo(cls.Id));
        Assert.That(FeatureMapModelBuilder.ResolveContainingInternalTypeId(_graph, ns.Id), Is.Null);
        Assert.That(FeatureMapModelBuilder.ResolveContainingInternalTypeId(_graph, asm.Id), Is.Null);
    }
}
