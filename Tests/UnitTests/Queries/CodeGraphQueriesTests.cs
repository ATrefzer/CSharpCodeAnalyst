using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.CodeGraph.Metrics;
using CSharpCodeAnalyst.CodeGraph.Queries;

namespace CodeParserTests.UnitTests.Queries;

[TestFixture]
public class CodeGraphQueriesTests
{
    private static CodeElement AddElement(
        CodeGraph graph,
        string id,
        CodeElementType type,
        string name,
        CodeElement? parent,
        bool isExternal = false,
        bool isGenerated = false)
    {
        var fullName = parent == null ? name : $"{parent.FullName}.{name}";
        var element = new CodeElement(id, type, name, fullName, parent)
        {
            IsExternal = isExternal,
            IsGenerated = isGenerated
        };
        parent?.Children.Add(element);
        graph.Nodes[id] = element;
        return element;
    }

    private static void AddRel(CodeElement source, CodeElement target, RelationshipType type)
    {
        source.Relationships.Add(new Relationship(source.Id, target.Id, type));
    }

    [Test]
    public void Registry_DefaultQueries_HaveUniqueIdsAndStartWithAllElements()
    {
        var queries = CodeGraphQueryRegistry.CreateDefaultQueries();

        Assert.Multiple(() =>
        {
            Assert.That(queries.Count, Is.GreaterThanOrEqualTo(9));
            Assert.That(queries[0].Id, Is.EqualTo(AllElementsQuery.QueryId));
            Assert.That(queries[0].DetailsHeader, Is.Null);
            Assert.That(queries.Select(q => q.Id).Distinct().Count(), Is.EqualTo(queries.Count));
            Assert.That(queries.Skip(1).All(q => !string.IsNullOrEmpty(q.DetailsHeader)), Is.True);
        });
    }

    [Test]
    public void EntryPointsQuery_FindsMainTopLevelAppStartupFunctionsAndHostedServices()
    {
        var graph = new CodeGraph();
        var asm = AddElement(graph, "asm", CodeElementType.Assembly, "DemoApp", null);
        var globalNs = AddElement(graph, "nsGlobal", CodeElementType.Namespace, CodeElement.GlobalNamespaceName, asm);
        var ns = AddElement(graph, "ns", CodeElementType.Namespace, "Demo", asm);

        var program = AddElement(graph, "clsProg", CodeElementType.Class, "Program", ns);
        AddElement(graph, "mMain", CodeElementType.Method, "Main", program);

        var app = AddElement(graph, "clsApp", CodeElementType.Class, "App", ns);
        AddElement(graph, "mGenMain", CodeElementType.Method, "Main", app, isGenerated: true);
        AddElement(graph, "mStartup", CodeElementType.Method, "OnStartup", app);

        AddElement(graph, "clsGlobal", CodeElementType.Class, "GlobalStatements", globalNs);

        var funcClass = AddElement(graph, "clsFunc", CodeElementType.Class, "OrderFunctions", ns);
        var funcMethod = AddElement(graph, "mFunc", CodeElementType.Method, "Run", funcClass);
        funcMethod.Attributes.Add("FunctionAttribute");

        var extHosted = AddElement(graph, "extHosted", CodeElementType.Interface, "IHostedService", null, isExternal: true);
        var worker = AddElement(graph, "clsWorker", CodeElementType.Class, "QueueWorker", ns);
        AddRel(worker, extHosted, RelationshipType.Implements);

        // External Main should be ignored.
        var extProg = AddElement(graph, "extProg", CodeElementType.Class, "ExtProgram", null, isExternal: true);
        AddElement(graph, "extMain", CodeElementType.Method, "Main", extProg, isExternal: true);

        var result = new EntryPointsQuery().Execute(new CodeQueryContext(graph));

        Assert.Multiple(() =>
        {
            Assert.That(result.Matches.Select(m => m.Element.Id).ToList(),
                Is.EqualTo(new[] { "mMain", "clsGlobal", "mStartup", "mFunc", "clsWorker", "mGenMain" }));
            Assert.That(result.Matches[0].Details, Is.EqualTo("Main"));
            Assert.That(result.Matches[1].Details, Is.EqualTo("Top-level statements"));
            Assert.That(result.Matches[2].Details, Is.EqualTo("App startup"));
            Assert.That(result.Matches[3].Details, Is.EqualTo("Function"));
            Assert.That(result.Matches[4].Details, Is.EqualTo("Hosted service"));
            Assert.That(result.Matches[5].Details, Is.EqualTo("Main (generated)"));
        });
    }

    [Test]
    public void ApiEndpointsQuery_FindsHttpControllersMcpToolsAndHubsWithNormalizedAttributes()
    {
        var graph = new CodeGraph();
        var asm = AddElement(graph, "asm", CodeElementType.Assembly, "WebApi", null);
        var ns = AddElement(graph, "ns", CodeElementType.Namespace, "Controllers", asm);

        var ordersCtrl = AddElement(graph, "clsOrders", CodeElementType.Class, "OrdersController", ns);
        ordersCtrl.Attributes.Add("ApiControllerAttribute");
        ordersCtrl.Attributes.Add("RouteAttribute");

        var getOrder = AddElement(graph, "mGetOrder", CodeElementType.Method, "GetOrder", ordersCtrl);
        getOrder.Attributes.Add("HttpGetAttribute");
        getOrder.Attributes.Add("HttpGet"); // Duplicate without suffix should be deduplicated.

        var mcpTools = AddElement(graph, "clsMcp", CodeElementType.Class, "ElementTools", ns);
        mcpTools.Attributes.Add("McpServerToolTypeAttribute");
        var searchTool = AddElement(graph, "mSearch", CodeElementType.Method, "Search", mcpTools);
        searchTool.Attributes.Add("McpServerToolAttribute");

        var extCtrlBase = AddElement(graph, "extCtrlBase", CodeElementType.Class, "ControllerBase", null, isExternal: true);
        var legacyCtrl = AddElement(graph, "clsLegacy", CodeElementType.Class, "LegacyController", ns);
        AddRel(legacyCtrl, extCtrlBase, RelationshipType.Inherits);

        var plainClass = AddElement(graph, "clsPlain", CodeElementType.Class, "Helper", ns);
        AddElement(graph, "mPlain", CodeElementType.Method, "DoWork", plainClass);

        var result = new ApiEndpointsQuery().Execute(new CodeQueryContext(graph));

        Assert.Multiple(() =>
        {
            Assert.That(result.Matches.Select(m => m.Element.Id).ToList(),
                Is.EqualTo(new[] { "mSearch", "mGetOrder", "clsMcp", "clsOrders", "clsLegacy" }));
            Assert.That(result.Matches.Single(m => m.Element.Id == "mGetOrder").Details, Is.EqualTo("[HttpGet]"));
            Assert.That(result.Matches.Single(m => m.Element.Id == "clsOrders").Details, Is.EqualTo("[ApiController, Route]"));
            Assert.That(result.Matches.Single(m => m.Element.Id == "mSearch").Details, Is.EqualTo("[McpServerTool]"));
            Assert.That(result.Matches.Single(m => m.Element.Id == "clsLegacy").Details, Is.EqualTo("Controller"));
        });
    }

    [Test]
    public void KeyAbstractionsQuery_CountsDistinctInternalImplementationsAndSubclasses()
    {
        var graph = new CodeGraph();
        var asm = AddElement(graph, "asm", CodeElementType.Assembly, "Core", null);
        var ns = AddElement(graph, "ns", CodeElementType.Namespace, "Domain", asm);

        var iRepo = AddElement(graph, "iRepo", CodeElementType.Interface, "IRepository", ns);
        var iRepoSave = AddElement(graph, "iRepoSave", CodeElementType.Method, "Save", iRepo);

        var baseSvc = AddElement(graph, "baseSvc", CodeElementType.Class, "BaseService", ns);

        var sqlRepo = AddElement(graph, "sqlRepo", CodeElementType.Class, "SqlRepository", ns);
        var sqlSave = AddElement(graph, "sqlSave", CodeElementType.Method, "Save", sqlRepo);
        AddRel(sqlRepo, iRepo, RelationshipType.Implements);
        AddRel(sqlSave, iRepoSave, RelationshipType.Implements); // Same type -> must not double count.

        var memRepo = AddElement(graph, "memRepo", CodeElementType.Class, "InMemoryRepository", ns);
        AddRel(memRepo, iRepo, RelationshipType.Implements);

        var orderSvc = AddElement(graph, "orderSvc", CodeElementType.Class, "OrderService", ns);
        AddRel(orderSvc, baseSvc, RelationshipType.Inherits);

        var extIface = AddElement(graph, "extIface", CodeElementType.Interface, "IDisposable", null, isExternal: true);
        AddRel(sqlRepo, extIface, RelationshipType.Implements);

        var result = new KeyAbstractionsQuery().Execute(new CodeQueryContext(graph));

        Assert.Multiple(() =>
        {
            Assert.That(result.Matches.Select(m => m.Element.Id).ToList(), Is.EqualTo(new[] { "iRepo", "baseSvc" }));
            Assert.That(result.Matches[0].Details, Is.EqualTo("2 implementations"));
            Assert.That(result.Matches[0].SortValue, Is.EqualTo(2));
            Assert.That(result.Matches[1].Details, Is.EqualTo("1 subclass"));
            Assert.That(result.Matches[1].SortValue, Is.EqualTo(1));
        });
    }

    [Test]
    public void ArchitectureQueries_RankCentralityBlastRadiusFanInAndFanOut()
    {
        // Graph:
        // Orchestrator -> ServiceA, ServiceB, CoreModel
        // ServiceA -> CoreModel
        // ServiceB -> CoreModel
        // CoreModel has FanIn=3, BlastRadius=3, highest PageRank.
        // Orchestrator has FanOut=3, FanIn=0.
        var graph = new CodeGraph();
        var asm = AddElement(graph, "asm", CodeElementType.Assembly, "App", null);
        var ns = AddElement(graph, "ns", CodeElementType.Namespace, "Core", asm);

        var core = AddElement(graph, "clsCore", CodeElementType.Class, "CoreModel", ns);
        var svcA = AddElement(graph, "clsA", CodeElementType.Class, "ServiceA", ns);
        var svcB = AddElement(graph, "clsB", CodeElementType.Class, "ServiceB", ns);
        var orch = AddElement(graph, "clsOrch", CodeElementType.Class, "Orchestrator", ns);
        AddElement(graph, "clsIsolated", CodeElementType.Class, "Isolated", ns);

        AddRel(orch, svcA, RelationshipType.Uses);
        AddRel(orch, svcB, RelationshipType.Uses);
        AddRel(orch, core, RelationshipType.Uses);
        AddRel(svcA, core, RelationshipType.Uses);
        AddRel(svcB, core, RelationshipType.Uses);

        var ctx = new CodeQueryContext(graph);

        var central = new MostCentralTypesQuery().Execute(ctx);
        var blast = new HighestBlastRadiusQuery().Execute(ctx);
        var fanIn = new HighFanInTypesQuery().Execute(ctx);
        var fanOut = new HighFanOutTypesQuery().Execute(ctx);

        Assert.Multiple(() =>
        {
            Assert.That(central.Matches[0].Element.Id, Is.EqualTo("clsCore"));
            Assert.That(central.Matches.Select(m => m.Element.Id), Does.Not.Contain("clsIsolated"));

            Assert.That(blast.Matches[0].Element.Id, Is.EqualTo("clsCore"));
            Assert.That(blast.Matches[0].SortValue, Is.EqualTo(3));
            Assert.That(blast.Matches[0].Details, Does.StartWith("3 types"));

            Assert.That(fanIn.Matches[0].Element.Id, Is.EqualTo("clsCore"));
            Assert.That(fanIn.Matches[0].SortValue, Is.EqualTo(3));

            Assert.That(fanOut.Matches[0].Element.Id, Is.EqualTo("clsOrch"));
            Assert.That(fanOut.Matches[0].SortValue, Is.EqualTo(3));
        });
    }

    [Test]
    public void LargestTypesQuery_UsesLocWhenMetricsExistAndExcludesNestedTypes()
    {
        var graph = new CodeGraph();
        var asm = AddElement(graph, "asm", CodeElementType.Assembly, "App", null);
        var ns = AddElement(graph, "ns", CodeElementType.Namespace, "Core", asm);

        var outer = AddElement(graph, "clsOuter", CodeElementType.Class, "Outer", ns);
        var outerM1 = AddElement(graph, "mOuter1", CodeElementType.Method, "Run", outer);
        var nested = AddElement(graph, "clsNested", CodeElementType.Class, "Nested", outer);
        var nestedM1 = AddElement(graph, "mNested1", CodeElementType.Method, "Work", nested);

        var big = AddElement(graph, "clsBig", CodeElementType.Class, "BigClass", ns);
        var bigM1 = AddElement(graph, "mBig1", CodeElementType.Method, "DoA", big);
        var bigM2 = AddElement(graph, "mBig2", CodeElementType.Method, "DoB", big);

        // Without metrics -> falls back to direct member count.
        var noMetricsResult = new LargestTypesQuery().Execute(new CodeQueryContext(graph));
        Assert.Multiple(() =>
        {
            Assert.That(noMetricsResult.Matches[0].Element.Id, Is.EqualTo("clsBig"));
            Assert.That(noMetricsResult.Matches[0].Details, Is.EqualTo("2 members"));
        });

        // With metrics -> uses own LOC and does NOT absorb nested class LOC into outer.
        var metrics = new MetricStore();
        metrics.Add(outerM1.Id, new MemberMetrics { CodeLines = 20, CyclomaticComplexity = 2 });
        metrics.Add(nestedM1.Id, new MemberMetrics { CodeLines = 200, CyclomaticComplexity = 10 });
        metrics.Add(bigM1.Id, new MemberMetrics { CodeLines = 50, CyclomaticComplexity = 5 });
        metrics.Add(bigM2.Id, new MemberMetrics { CodeLines = 40, CyclomaticComplexity = 3 });

        var withMetricsResult = new LargestTypesQuery().Execute(new CodeQueryContext(graph, metrics));
        Assert.Multiple(() =>
        {
            Assert.That(withMetricsResult.Matches.Select(m => m.Element.Id).ToList(),
                Is.EqualTo(new[] { "clsNested", "clsBig", "clsOuter" }));
            Assert.That(withMetricsResult.Matches[0].Details, Is.EqualTo("200 LOC · 1 member"));
            Assert.That(withMetricsResult.Matches[1].Details, Is.EqualTo("90 LOC · 2 members"));
            Assert.That(withMetricsResult.Matches[2].Details, Is.EqualTo("20 LOC · 1 member"));
        });
    }

    [Test]
    public void ComplexMethodsQuery_ReturnsNoticeWithoutMetricsAndRanksByComplexityWithMetrics()
    {
        var graph = new CodeGraph();
        var asm = AddElement(graph, "asm", CodeElementType.Assembly, "App", null);
        var cls = AddElement(graph, "cls", CodeElementType.Class, "Engine", asm);
        var simple = AddElement(graph, "mSimple", CodeElementType.Method, "Simple", cls);
        var complex = AddElement(graph, "mComplex", CodeElementType.Method, "Complex", cls);
        var generated = AddElement(graph, "mGen", CodeElementType.Method, "Generated", cls, isGenerated: true);

        var emptyResult = new ComplexMethodsQuery().Execute(new CodeQueryContext(graph));
        Assert.Multiple(() =>
        {
            Assert.That(emptyResult.Matches, Is.Empty);
            Assert.That(emptyResult.Notice, Is.Not.Null.And.Not.Empty);
        });

        var metrics = new MetricStore();
        metrics.Add(simple.Id, new MemberMetrics { CodeLines = 10, CyclomaticComplexity = 2 });
        metrics.Add(complex.Id, new MemberMetrics { CodeLines = 85, CyclomaticComplexity = 19 });
        metrics.Add(generated.Id, new MemberMetrics { CodeLines = 500, CyclomaticComplexity = 99 });

        var result = new ComplexMethodsQuery().Execute(new CodeQueryContext(graph, metrics));
        Assert.Multiple(() =>
        {
            Assert.That(result.Notice, Is.Null);
            Assert.That(result.Matches.Select(m => m.Element.Id).ToList(), Is.EqualTo(new[] { "mComplex", "mSimple" }));
            Assert.That(result.Matches[0].Details, Is.EqualTo("CC 19 · 85 LOC"));
            Assert.That(result.Matches[0].SortValue, Is.EqualTo(19));
        });
    }
}
