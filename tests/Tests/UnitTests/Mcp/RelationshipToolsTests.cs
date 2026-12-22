using CodeParserTests.Helper;
using CSharpCodeAnalyst.CodeGraph.Declarations;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Mcp.Contracts;
using CSharpCodeAnalyst.Mcp.Tools;

namespace CodeParserTests.UnitTests.Mcp;

/// <summary>
///     Tests for <see cref="RelationshipTools" />.
///     <para>
///         The fixture is the smallest arrangement that still has every trap in it: a class whose
///         members call each other (internal), a member calling out of the class (crossing), and a
///         caller that only reaches an implementation through an interface.
///     </para>
///     <code>
///     OrderController.Post  --Calls-->      IOrderService.Place
///     OrderService.Place    --Implements--> IOrderService.Place
///     OrderService.Place    --Calls-->      OrderService.Validate   (internal to OrderService)
///     OrderService.Place    --Calls-->      OrderRepository.Save    (leaves OrderService)
///     </code>
/// </summary>
[TestFixture]
public class RelationshipToolsTests
{
    [SetUp]
    public void SetUp()
    {
        _graph = new TestCodeGraph();
        var assembly = _graph.CreateAssembly("Sample.Core");
        var ns = _graph.CreateNamespace("Services", assembly);

        _contract = _graph.CreateInterface("IOrderService", ns);
        _contractPlace = _graph.CreateMethod("IOrderService.Place", _contract);

        _orderService = _graph.CreateClass("OrderService", ns);
        _place = _graph.CreateMethod("OrderService.Place", _orderService);
        _validate = _graph.CreateMethod("OrderService.Validate", _orderService);

        _repository = _graph.CreateClass("OrderRepository", ns);
        _save = _graph.CreateMethod("OrderRepository.Save", _repository);

        _controller = _graph.CreateClass("OrderController", ns);
        _post = _graph.CreateMethod("OrderController.Post", _controller);

        Link(_place, _contractPlace, RelationshipType.Implements);
        Link(_place, _validate, RelationshipType.Calls);
        Link(_place, _save, RelationshipType.Calls);
        Link(_post, _contractPlace, RelationshipType.Calls);

        _tools = new RelationshipTools(FakeSnapshotSource.With(_graph));
    }

    private TestCodeGraph _graph = null!;
    private CodeElement _contract = null!;
    private CodeElement _contractPlace = null!;
    private CodeElement _orderService = null!;
    private CodeElement _place = null!;
    private CodeElement _validate = null!;
    private CodeElement _repository = null!;
    private CodeElement _save = null!;
    private CodeElement _controller = null!;
    private CodeElement _post = null!;
    private RelationshipTools _tools = null!;

    private static void Link(CodeElement source, CodeElement target, RelationshipType type)
    {
        source.Relationships.Add(new Relationship(source.Id, target.Id, type));
    }

    [Test]
    public async Task Outgoing_ListsWhatTheElementItselfDependsOn()
    {
        var answer = await _tools.FindOutgoingRelationshipsAsync(_place.Id);

        Assert.Multiple(() =>
        {
            Assert.That(answer, Does.Contain("3 relationship(s)"));
            Assert.That(answer, Does.Contain(_validate.Id));
            Assert.That(answer, Does.Contain(_save.Id));
            Assert.That(answer, Does.Contain(_contractPlace.Id));
        });
    }

    /// <summary>
    ///     The semantics that is easiest to get wrong. "deep" means relationships crossing the
    ///     element's boundary, not everything inside it: Place calling Validate stays within
    ///     OrderService and is deliberately absent. Without the note in the answer a caller would
    ///     conclude that call does not exist.
    /// </summary>
    [Test]
    public async Task OutgoingDeep_ReportsWhatLeavesTheClassButNotWhatStaysInside()
    {
        var answer = await _tools.FindOutgoingRelationshipsAsync(_orderService.Id, true);

        Assert.Multiple(() =>
        {
            Assert.That(answer, Does.Contain(_save.Id), "the call leaving the class");
            Assert.That(answer, Does.Contain(_contractPlace.Id), "the interface it implements");
            Assert.That(answer, Does.Not.Contain(_validate.Id), "internal call must not be listed");
            Assert.That(answer, Does.Contain("internal and not shown"),
                "the absence has to be explained, or it reads as a finding");
        });
    }

    [Test]
    public async Task Outgoing_WithoutDeep_DoesNotDescendIntoMembers()
    {
        var answer = await _tools.FindOutgoingRelationshipsAsync(_orderService.Id);

        Assert.That(answer, Does.Contain("No relationships found"));
    }

    /// <summary>
    ///     The question the tool exists for: "who implements this interface". A direct implementation is
    ///     only half the answer - a type deriving from that implementation is one too, and it is exactly
    ///     the one a single hop would miss.
    /// </summary>
    [Test]
    public async Task Inheritance_Interface_ReachesImplementationsOverSeveralLevels()
    {
        var special = GiveTheContractAnImplementationHierarchy();

        var answer = await _tools.FindInheritanceAsync(_contract.Id);

        Assert.Multiple(() =>
        {
            Assert.That(answer, Does.Contain($"id={_orderService.Id}"), "the direct implementation");
            Assert.That(answer, Does.Contain($"id={special.Id}"), "and the type below it");
            Assert.That(answer, Does.Contain("Derived from / implemented by (2)"));
        });
    }

    /// <summary>
    ///     Indentation is the only thing that tells a reader how far down an entry sits, and the tool
    ///     says so in its header - so the deeper type has to be indented further than the direct one.
    /// </summary>
    [Test]
    public async Task Inheritance_IndentsAnEntryByItsDistance()
    {
        var special = GiveTheContractAnImplementationHierarchy();

        var answer = await _tools.FindInheritanceAsync(_contract.Id);

        Assert.That(IndentOfLineWith(answer, special.Id),
            Is.GreaterThan(IndentOfLineWith(answer, _orderService.Id)));
    }

    [Test]
    public async Task Inheritance_ReportsBothDirectionsAtOnce()
    {
        var special = GiveTheContractAnImplementationHierarchy();

        var answer = await _tools.FindInheritanceAsync(_orderService.Id);

        Assert.Multiple(() =>
        {
            Assert.That(answer, Does.Contain($"id={_contract.Id}"), "the interface above");
            Assert.That(answer, Does.Contain($"id={special.Id}"), "the type below");
        });
    }

    /// <summary>
    ///     A member is a reasonable thing to ask about: the override chain is the same question one
    ///     level down, and the tool description promises it works.
    /// </summary>
    [Test]
    public async Task Inheritance_Member_ReportsTheDeclarationItImplements()
    {
        var answer = await _tools.FindInheritanceAsync(_place.Id);

        Assert.Multiple(() =>
        {
            Assert.That(answer, Does.Contain($"id={_contractPlace.Id}"));
            Assert.That(answer, Does.Contain("Derives from / implements (1)"));
        });
    }

    /// <summary>
    ///     "Nothing derives from this" is one keystroke away from being read as "nothing uses this", and
    ///     the two have very different consequences. The answer has to keep them apart.
    /// </summary>
    [Test]
    public async Task Inheritance_WithoutAnyHierarchy_DoesNotReadAsUnused()
    {
        var answer = await _tools.FindInheritanceAsync(_repository.Id);

        Assert.Multiple(() =>
        {
            Assert.That(answer, Does.Contain("No inheritance relationships"));
            Assert.That(answer, Does.Contain("find_incoming_relationships"));
        });
    }

    [Test]
    public async Task Inheritance_UnknownId_SaysSo()
    {
        var answer = await _tools.FindInheritanceAsync("no-such-id");

        Assert.That(answer, Does.Contain("search_elements"));
    }

    /// <summary>
    ///     Puts a second level under the interface: OrderService implements it, SpecialOrderService
    ///     inherits from OrderService.
    /// </summary>
    private CodeElement GiveTheContractAnImplementationHierarchy()
    {
        Link(_orderService, _contract, RelationshipType.Implements);

        var special = _graph.CreateClass("SpecialOrderService", _orderService.Parent);
        Link(special, _orderService, RelationshipType.Inherits);
        return special;
    }

    private static int IndentOfLineWith(string answer, string id)
    {
        var line = answer.Split('\n').Single(l => l.Contains($"id={id}", StringComparison.Ordinal));
        return line.Length - line.TrimStart().Length;
    }

    [Test]
    public async Task Incoming_ListsWhatDependsOnTheElement()
    {
        var answer = await _tools.FindIncomingRelationshipsAsync(_contractPlace.Id);

        Assert.Multiple(() =>
        {
            Assert.That(answer, Does.Contain(_post.Id), "the caller");
            Assert.That(answer, Does.Contain(_place.Id), "the implementation");
        });
    }

    /// <summary>
    ///     Nothing calls the concrete method directly - every caller arrives through the interface. The
    ///     answer is formally correct and practically misleading, so it has to say what it does not
    ///     prove.
    /// </summary>
    [Test]
    public async Task IncomingCalls_WithoutAbstractions_MissesCallersGoingThroughAnInterface()
    {
        var answer = await _tools.FindIncomingCallsAsync(_place.Id, false);

        Assert.Multiple(() =>
        {
            Assert.That(answer, Does.Contain("No callers found"));
            Assert.That(answer, Does.Contain("does not prove the method is unused"));
        });
    }

    [Test]
    public async Task IncomingCalls_WithAbstractions_FindsTheCallerThroughTheInterface()
    {
        var answer = await _tools.FindIncomingCallsAsync(_place.Id);

        Assert.Multiple(() =>
        {
            Assert.That(answer, Does.Contain(_post.Id));
            Assert.That(answer, Does.Contain("Heuristic"));
        });
    }

    [Test]
    public async Task IncomingCalls_DoesNotReportTheMethodAsItsOwnCaller()
    {
        Link(_validate, _place, RelationshipType.Calls);

        var answer = await _tools.FindIncomingCallsAsync(_place.Id, false);

        Assert.That(answer, Does.Contain(_validate.Id));
        Assert.That(answer, Does.Contain("1 caller(s)"));
    }

    /// <summary>
    ///     Both ends are expanded to their contents first, so asking about two classes has to surface
    ///     the chain between their methods - that is the whole point of the tool.
    /// </summary>
    [Test]
    public async Task PathsBetween_TwoClasses_FindsTheChainBetweenTheirMembers()
    {
        var answer = await _tools.FindPathsBetweenAsync(_orderService.Id, _repository.Id);

        Assert.Multiple(() =>
        {
            Assert.That(answer, Does.Contain("OrderService.Place"));
            Assert.That(answer, Does.Contain("--Calls-->"));
            Assert.That(answer, Does.Contain("OrderRepository.Save"));
        });
    }

    [Test]
    public async Task PathsBetween_UnconnectedElements_SaysWhatThatDoesAndDoesNotMean()
    {
        var lonely = _graph.CreateClass("Unrelated");

        var answer = await _tools.FindPathsBetweenAsync(_orderService.Id, lonely.Id);

        Assert.Multiple(() =>
        {
            Assert.That(answer, Does.Contain("No dependency chain"));
            Assert.That(answer, Does.Contain("raise maxLength"));
            Assert.That(answer, Does.Contain("shared parent"));
        });
    }

    /// <summary>
    ///     Containment is not a dependency. If it were, every two elements under the same assembly
    ///     would be "connected" and the tool would answer nothing useful ever again.
    /// </summary>
    [Test]
    public async Task PathsBetween_SiblingsWithNoDependency_AreNotConnectedThroughTheirParent()
    {
        var answer = await _tools.FindPathsBetweenAsync(_controller.Id, _repository.Id);

        Assert.That(answer, Does.Contain("No dependency chain"));
    }

    [Test]
    public async Task AllTools_WithAnUnknownId_ExplainInsteadOfFailing()
    {
        var outgoing = await _tools.FindOutgoingRelationshipsAsync("nope");
        var incoming = await _tools.FindIncomingRelationshipsAsync("nope");
        var calls = await _tools.FindIncomingCallsAsync("nope");
        var paths = await _tools.FindPathsBetweenAsync("nope", _place.Id);

        Assert.Multiple(() =>
        {
            Assert.That(outgoing, Does.Contain("search_elements"));
            Assert.That(incoming, Does.Contain("search_elements"));
            Assert.That(calls, Does.Contain("search_elements"));
            Assert.That(paths, Does.Contain("search_elements"));
        });
    }

    [Test]
    public async Task AllTools_WithoutAProject_SaySo()
    {
        var tools = new RelationshipTools(FakeSnapshotSource.Empty());

        Assert.Multiple(async () =>
        {
            Assert.That(await tools.FindOutgoingRelationshipsAsync("x"), Does.Contain("No project"));
            Assert.That(await tools.FindIncomingRelationshipsAsync("x"), Does.Contain("No project"));
            Assert.That(await tools.FindIncomingCallsAsync("x"), Does.Contain("No project"));
            Assert.That(await tools.FindPathsBetweenAsync("x", "y"), Does.Contain("No project"));
        });
    }

    /// <summary>
    ///     "class Derived : Base, IRun" with Run declared in Base. There is no edge between Base.Run and
    ///     IRun.Run, only what the parser recorded beside the graph.
    /// </summary>
    private (CodeElement Member, CodeElement ContractMember, CodeElement Caller) CreateInheritedImplementation()
    {
        var contract = _graph.CreateInterface("IRun");
        var contractMember = _graph.CreateMethod("IRun.Run", contract);
        var baseClass = _graph.CreateClass("RunBase");
        var member = _graph.CreateMethod("RunBase.Run", baseClass);
        var derived = _graph.CreateClass("Runner");
        var caller = _graph.CreateMethod("OrderController.Start", _controller);
        Link(derived, baseClass, RelationshipType.Inherits);
        Link(derived, contract, RelationshipType.Implements);
        Link(caller, contractMember, RelationshipType.Calls);

        var contracts = new ExternalContractStore();
        contracts.AddInheritedImplementation(member.Id, contractMember.Id, derived.Id);
        _tools = new RelationshipTools(new FakeSnapshotSource(new GraphSnapshot(_graph) { ExternalContracts = contracts }));
        return (member, contractMember, caller);
    }

    [Test]
    public async Task IncomingCalls_OfAnInheritedImplementation_FindsTheCallerThroughTheInterface()
    {
        var (member, _, caller) = CreateInheritedImplementation();

        var answer = await _tools.FindIncomingCallsAsync(member.Id);

        Assert.Multiple(() =>
        {
            Assert.That(answer, Does.Contain(caller.Id));
            Assert.That(answer, Does.Not.Contain("[Class]"), "route types must not be counted as callers");
            Assert.That(answer, Does.Not.Contain("[Interface]"), "route types must not be counted as callers");
        });
    }

    [Test]
    public async Task Inheritance_OfAnInheritedImplementation_NamesTheOtherSideAndTheTypeBetween()
    {
        var (member, contractMember, _) = CreateInheritedImplementation();

        var fromMember = await _tools.FindInheritanceAsync(member.Id);
        var fromContract = await _tools.FindInheritanceAsync(contractMember.Id);

        Assert.Multiple(() =>
        {
            Assert.That(fromMember, Does.Contain(contractMember.Id).And.Contain("through: ").And.Contain("Runner"));
            Assert.That(fromContract, Does.Contain(member.Id));
            Assert.That(fromMember, Does.Not.Contain("No inheritance relationships"));
        });
    }

    [Test]
    public async Task Inheritance_OfAnInheritedProperty_FindsTheOtherSideThroughItsAccessors()
    {
        var contract = _graph.CreateInterface("IHasTitle");
        var contractProp = _graph.CreateProperty("IHasTitle.Title", contract);
        var contractGet = _graph.CreatePropertyAccessor("IHasTitle.get_Title", contractProp);
        var baseClass = _graph.CreateClass("TitleBase");
        var baseProp = _graph.CreateProperty("TitleBase.Title", baseClass);
        var baseGet = _graph.CreatePropertyAccessor("TitleBase.get_Title", baseProp);
        var derived = _graph.CreateClass("TitledDerived");
        Link(derived, baseClass, RelationshipType.Inherits);
        Link(derived, contract, RelationshipType.Implements);

        var contracts = new ExternalContractStore();
        contracts.AddInheritedImplementation(baseGet.Id, contractGet.Id, derived.Id);
        var tools = new RelationshipTools(new FakeSnapshotSource(new GraphSnapshot(_graph) { ExternalContracts = contracts }));

        var fromBaseProp = await tools.FindInheritanceAsync(baseProp.Id);
        var fromContractProp = await tools.FindInheritanceAsync(contractProp.Id);

        Assert.Multiple(() =>
        {
            Assert.That(fromBaseProp, Does.Contain(contractProp.Id).And.Contain("TitledDerived"));
            Assert.That(fromContractProp, Does.Contain(baseProp.Id).And.Contain("TitledDerived"));
            Assert.That(fromBaseProp, Does.Not.Contain("No inheritance relationships"));
        });
    }

    [Test]
    public async Task Inheritance_OfAProperty_ReportsPropertiesNotAccessors()
    {
        // interface IHas { int Value { get; set; } }, class Has : IHas - the edges sit on the accessors.
        var contractProp = _graph.CreateProperty("IHas.Value", _graph.CreateInterface("IHas"));
        var prop = _graph.CreateProperty("Has.Value", _graph.CreateClass("Has"));
        foreach (var accessor in new[] { "get_Value", "set_Value" })
        {
            Link(_graph.CreatePropertyAccessor("Has." + accessor, prop),
                _graph.CreatePropertyAccessor("IHas." + accessor, contractProp), RelationshipType.Implements);
        }

        var upwards = await _tools.FindInheritanceAsync(prop.Id);
        var downwards = await _tools.FindInheritanceAsync(contractProp.Id);

        Assert.Multiple(() =>
        {
            Assert.That(upwards, Does.Contain("Derives from / implements (1)").And.Contain("id=" + contractProp.Id));
            Assert.That(downwards, Does.Contain("Derived from / implemented by (1)").And.Contain("id=" + prop.Id));
        });
    }

    [Test]
    public async Task Inheritance_WithACutEdge_NoLongerReportsTheInheritedImplementation()
    {
        var (member, _, _) = CreateInheritedImplementation();
        var runner = _graph.Nodes.Values.Single(n => n.Name == "Runner");
        runner.Relationships.RemoveWhere(r => r.Type == RelationshipType.Implements);

        Assert.That(await _tools.FindInheritanceAsync(member.Id), Does.Contain("No inheritance relationships"));
    }

    [Test]
    public async Task Inheritance_WithStaleInheritedEntries_StillReportsNoInheritance()
    {
        var baseClass = _graph.CreateClass("StaleBase");
        var member = _graph.CreateMethod("StaleBase.Run", baseClass);
        var contract = _graph.CreateInterface("IStaleRun");
        var contractMember = _graph.CreateMethod("IStaleRun.Run", contract);

        // Implementing type was removed from the graph (e.g. refactoring simulation).
        var contracts = new ExternalContractStore();
        contracts.AddInheritedImplementation(member.Id, contractMember.Id, "DeletedDerived");
        var tools = new RelationshipTools(new FakeSnapshotSource(new GraphSnapshot(_graph) { ExternalContracts = contracts }));

        var answer = await tools.FindInheritanceAsync(member.Id);

        Assert.That(answer, Does.Contain("No inheritance relationships"));
    }

    [Test]
    public async Task Inheritance_CapsInheritedImplementationsAtLimit()
    {
        var contract = _graph.CreateInterface("IManyRun");
        var contractMember = _graph.CreateMethod("IManyRun.Run", contract);
        var baseClass = _graph.CreateClass("ManyBase");
        var member = _graph.CreateMethod("ManyBase.Run", baseClass);
        var d1 = _graph.CreateClass("ManyDerived1");
        var d2 = _graph.CreateClass("ManyDerived2");
        foreach (var derived in new[] { d1, d2 })
        {
            Link(derived, baseClass, RelationshipType.Inherits);
            Link(derived, contract, RelationshipType.Implements);
        }

        var contracts = new ExternalContractStore();
        contracts.AddInheritedImplementation(member.Id, contractMember.Id, d1.Id);
        contracts.AddInheritedImplementation(member.Id, contractMember.Id, d2.Id);
        var tools = new RelationshipTools(new FakeSnapshotSource(new GraphSnapshot(_graph) { ExternalContracts = contracts }));

        var answer = await tools.FindInheritanceAsync(member.Id, limit: 1);

        Assert.That(answer, Does.Contain("1 more inherited implementation(s) not shown (2 in total)"));
    }
}
