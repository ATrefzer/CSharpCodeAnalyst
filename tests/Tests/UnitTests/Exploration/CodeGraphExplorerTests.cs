using CodeParserTests.Helper;
using CSharpCodeAnalyst.CodeGraph.Exploration;
using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CodeParserTests.UnitTests.Exploration;

[TestFixture]
public class CodeGraphExplorerTests
{

    [SetUp]
    public void SetUp()
    {
        _graph = new TestCodeGraph();
        _explorer = new CodeGraphExplorer();
        _explorer.LoadCodeGraph(_graph);
    }

    private TestCodeGraph _graph = null!;
    private CodeGraphExplorer _explorer = null!;

    private Relationship Rel(CodeElement source, CodeElement target, RelationshipType type, RelationshipAttribute attributes = RelationshipAttribute.None)
    {
        var r = new Relationship(source.Id, target.Id, type, attributes);
        source.Relationships.Add(r);
        return r;
    }

    [Test]
    public void GetElements_ReturnsExisting_IgnoresMissing()
    {
        var a = _graph.CreateClass("A");
        var b = _graph.CreateMethod("B", a);
        var list = _explorer.GetElements(["A", "B", "C"]);
        Assert.That(list, Is.EquivalentTo([a, b]));
    }

    [Test]
    public void ExploreWithAccessors_OnProperty_IncludesAccessorNodesAndTheirRelationships()
    {
        var cls = _graph.CreateClass("Cls");
        var prop = _graph.CreateProperty("Prop", cls);
        var getter = _graph.CreatePropertyAccessor("get_Prop", prop);
        var setter = _graph.CreatePropertyAccessor("set_Prop", prop);
        var caller = _graph.CreateMethod("Caller", cls);

        // Caller calls the getter (the call lives on the accessor, not the property).
        var call = Rel(caller, getter, RelationshipType.Calls);

        var result = _explorer.ExploreWithAccessors(prop.Id, _explorer.FindIncomingCalls);

        Assert.Multiple(() =>
        {
            // The property and BOTH accessors must be present so every relationship has valid endpoints.
            Assert.That(result.Elements.Select(e => e.Id),
                Is.SupersetOf([prop.Id, getter.Id, setter.Id, caller.Id]));
            Assert.That(result.Relationships, Does.Contain(call));
        });
    }

    [Test]
    public void ExploreWithAccessors_OnAccessor_ActsOnlyOnThatNode()
    {
        var cls = _graph.CreateClass("Cls");
        var prop = _graph.CreateProperty("Prop", cls);
        var getter = _graph.CreatePropertyAccessor("get_Prop", prop);
        var setter = _graph.CreatePropertyAccessor("set_Prop", prop);
        var getCaller = _graph.CreateMethod("GetCaller", cls);
        var setCaller = _graph.CreateMethod("SetCaller", cls);

        var getCall = Rel(getCaller, getter, RelationshipType.Calls);
        Rel(setCaller, setter, RelationshipType.Calls);

        // Invoked directly on the getter: only the getter is the start, no expansion to
        // the property or the sibling setter.
        var result = _explorer.ExploreWithAccessors(getter.Id, _explorer.FindIncomingCalls);

        Assert.Multiple(() =>
        {
            Assert.That(result.Elements.Select(e => e.Id), Is.EquivalentTo([getter.Id, getCaller.Id]));
            Assert.That(result.Relationships, Is.EquivalentTo([getCall]));
        });
    }

    [Test]
    public void GetWithPropertyAccessors_OnProperty_ReturnsPropertyAndAccessors()
    {
        var cls = _graph.CreateClass("Cls");
        var prop = _graph.CreateProperty("Prop", cls);
        var getter = _graph.CreatePropertyAccessor("get_Prop", prop);
        var setter = _graph.CreatePropertyAccessor("set_Prop", prop);
        // A nested non-accessor child must not be collected.
        var field = _graph.CreateField("BackingField", prop);

        var ids = _explorer.GetWithPropertyAccessors(prop.Id);

        Assert.That(ids, Is.EquivalentTo([prop.Id, getter.Id, setter.Id]));
        Assert.That(ids, Does.Not.Contain(field.Id));
    }

    [Test]
    public void GetWithPropertyAccessors_OnNonProperty_ReturnsOnlyItself()
    {
        var cls = _graph.CreateClass("Cls");
        var method = _graph.CreateMethod("M", cls);

        var ids = _explorer.GetWithPropertyAccessors(method.Id);

        Assert.That(ids, Is.EquivalentTo([method.Id]));
    }

    /// <summary>
    ///     Records inherit and implement like classes; leaving them out of the inheritance
    ///     collection made FindFullInheritanceTree blind for record specializations - and with
    ///     it the forbidden-hierarchy calculation of the call heuristic.
    /// </summary>
    [Test]
    public void FindFullInheritanceTree_IncludesRecordSpecializations()
    {
        var baseClass = _graph.CreateClass("Base");
        var derivedClass = _graph.CreateClass("DerivedClass");
        var derivedRecord = _graph.CreateRecord("DerivedRecord");
        Rel(derivedClass, baseClass, RelationshipType.Inherits);
        Rel(derivedRecord, baseClass, RelationshipType.Inherits);

        var result = _explorer.FindFullInheritanceTree(baseClass.Id);

        Assert.That(result.Elements.Select(e => e.Id),
            Is.EquivalentTo([baseClass.Id, derivedClass.Id, derivedRecord.Id]));
    }

    /// <summary>
    ///     Implicit calls are calls without any call-kind attribute. An orthogonal attribute
    ///     (e.g. IsMethodGroup) must not turn an implicit call into an instance call - the two
    ///     places interpreting the attributes (IsCallAllowed / CreateContextForCaller) share
    ///     this classification.
    /// </summary>
    [TestCase(RelationshipAttribute.None, true)]
    [TestCase(RelationshipAttribute.IsThisCall, true)]
    [TestCase(RelationshipAttribute.IsBaseCall, true)]
    [TestCase(RelationshipAttribute.IsMethodGroup, true)]
    [TestCase(RelationshipAttribute.IsInstanceCall, false)]
    [TestCase(RelationshipAttribute.IsStaticCall, false)]
    [TestCase(RelationshipAttribute.IsExtensionMethodCall, false)]
    [TestCase(RelationshipAttribute.IsInstanceCall | RelationshipAttribute.IsMethodGroup, false)]
    public void DispatchesOnCurrentInstance_ClassifiesByCallKindFlagsOnly(
        RelationshipAttribute attributes, bool expected)
    {
        var call = new Relationship("source", "target", RelationshipType.Calls, attributes);

        Assert.That(call.DispatchesOnCurrentInstance(), Is.EqualTo(expected));
    }

    /// <summary>
    ///     Pins the result contract: only the start element, the involved elements and the
    ///     containers connecting them belong to the result - descendants without any
    ///     relationship stay out.
    /// </summary>
    [Test]
    public void FindOutgoingRelationshipsDeep_OmitsUninvolvedChildren_AndFillsHierarchyToTheStart()
    {
        var ns = _graph.CreateNamespace("Ns");
        var cls = _graph.CreateClass("Cls", ns);
        var involved = _graph.CreateMethod("Involved", cls);
        _graph.CreateMethod("Uninvolved", cls);
        var other = _graph.CreateClass("Other");
        var target = _graph.CreateMethod("Target", other);

        var call = Rel(involved, target, RelationshipType.Calls);

        var result = _explorer.FindOutgoingRelationshipsDeep(ns.Id);

        Assert.That(result.Relationships, Is.EquivalentTo([call]));

        // "Cls" connects the involved method to the start namespace; the uninvolved sibling
        // method stays out, and the external target comes without its ancestors.
        Assert.That(result.Elements.Select(e => e.Id),
            Is.EquivalentTo([ns.Id, cls.Id, involved.Id, target.Id]));
    }

    [Test]
    public void FindIncomingRelationshipsDeep_OmitsUninvolvedChildren()
    {
        var cls = _graph.CreateClass("Cls");
        var involved = _graph.CreateMethod("Involved", cls);
        _graph.CreateMethod("Uninvolved", cls);
        var other = _graph.CreateClass("Other");
        var caller = _graph.CreateMethod("Caller", other);

        var call = Rel(caller, involved, RelationshipType.Calls);

        var result = _explorer.FindIncomingRelationshipsDeep(cls.Id);

        Assert.That(result.Relationships, Is.EquivalentTo([call]));
        Assert.That(result.Elements.Select(e => e.Id),
            Is.EquivalentTo([cls.Id, involved.Id, caller.Id]));
    }

    [Test]
    public void FindParents_ReturnsDistinctParents()
    {
        var cls = _graph.CreateClass("Cls");
        var m1 = _graph.CreateMethod("M1", cls);
        var m2 = _graph.CreateMethod("M2", cls);
        var result = _explorer.FindParents([m1.Id, m2.Id]);
        Assert.That(result.Elements, Is.EquivalentTo([cls]));
        Assert.That(result.Relationships, Is.Empty);
    }

    [Test]
    public void FindMissingTypesForLonelyTypeMembers_AddsContainers()
    {
        var asm = _graph.CreateAssembly("Asm");
        var ns = _graph.CreateNamespace("Ns", asm);
        var cls = _graph.CreateClass("Cls", ns);
        var m = _graph.CreateMethod("M", cls);
        var known = new HashSet<string> { m.Id }; // only method known
        var result = _explorer.FindMissingTypesForLonelyTypeMembers(known);
        Assert.That(result.Elements.Any(e => e.Id == cls.Id));
    }

    [Test]
    public void FindGapsInHierarchy_FillsIntermediateContainers()
    {
        var asm = _graph.CreateAssembly("Asm");
        var ns = _graph.CreateNamespace("Ns", asm);
        var cls = _graph.CreateClass("Cls", ns);
        var m = _graph.CreateMethod("M", cls);
        var known = new HashSet<string> { asm.Id, m.Id }; // gap: Ns, Cls missing
        var result = _explorer.FindGapsInHierarchy(known);
        Assert.That(result.Elements.Select(e => e.Id).ToHashSet().SetEquals([ns.Id, cls.Id]));
    }

    [Test]
    public void FindGapsInHierarchy_WithIdsToCompleteNarrowerThanKnownIds_StillFindsTheGap()
    {
        // The canvas already has Asm and Ns; only M is newly added. Walking just the new id (not every
        // id in knownIds) must still find the gap, because ancestry is checked against knownIds, not
        // against idsToComplete. The walk starts at the outermost known ancestor (Asm) and adds
        // everything from there down to M, which includes Ns even though it is already known too - the
        // result can overlap knownIds, that overlap is harmless for a caller that unions the two.
        var asm = _graph.CreateAssembly("Asm");
        var ns = _graph.CreateNamespace("Ns", asm);
        var cls = _graph.CreateClass("Cls", ns);
        var m = _graph.CreateMethod("M", cls);

        var idsToComplete = new HashSet<string> { m.Id };
        var knownIds = new HashSet<string> { asm.Id, ns.Id, m.Id }; // Cls missing

        var result = _explorer.FindGapsInHierarchy(idsToComplete, knownIds);

        Assert.That(result.Elements.Select(e => e.Id), Is.EquivalentTo(new[] { ns.Id, cls.Id }));
    }

    [Test]
    public void FindGapsInHierarchy_NeverIntroducesAnIdOutsideTheKnownHierarchy()
    {
        // The narrower overload only ever completes ancestry that is actually reachable from the given
        // ids - it must not pull in unrelated siblings just because they exist in the same graph.
        var asm = _graph.CreateAssembly("Asm");
        var ns = _graph.CreateNamespace("Ns", asm);
        var cls = _graph.CreateClass("Cls", ns);
        var m = _graph.CreateMethod("M", cls);
        var unrelated = _graph.CreateClass("Unrelated", ns);

        var idsToComplete = new HashSet<string> { m.Id };
        var knownIds = new HashSet<string> { asm.Id, m.Id };

        var result = _explorer.FindGapsInHierarchy(idsToComplete, knownIds);

        Assert.That(result.Elements.Select(e => e.Id), Does.Not.Contain(unrelated.Id));
    }

    [Test]
    public void FindOutgoingCalls_DirectCalls()
    {
        var cls = _graph.CreateClass("Cls");
        var m1 = _graph.CreateMethod("M1", cls);
        var m2 = _graph.CreateMethod("M2", cls);
        Rel(m1, m2, RelationshipType.Calls);
        var result = _explorer.FindOutgoingCalls(m1.Id);
        Assert.That(result.Elements, Is.EquivalentTo([m2]));
        Assert.That(result.Relationships.Count(), Is.EqualTo(1));
    }

    [Test]
    public void FindIncomingCalls_DirectCallers()
    {
        var cls = _graph.CreateClass("Cls");
        var target = _graph.CreateMethod("Target", cls);
        var caller = _graph.CreateMethod("Caller", cls);
        Rel(caller, target, RelationshipType.Calls);
        var result = _explorer.FindIncomingCalls(target.Id);
        Assert.That(result.Elements, Is.EquivalentTo([caller]));
        Assert.That(result.Relationships.Count(), Is.EqualTo(1));
    }

    [Test]
    public void FindIncomingCallsRecursive_TracesChain()
    {
        var cls = _graph.CreateClass("Cls");
        var m1 = _graph.CreateMethod("M1", cls);
        var m2 = _graph.CreateMethod("M2", cls);
        var m3 = _graph.CreateMethod("M3", cls);
        Rel(m2, m1, RelationshipType.Calls);
        Rel(m3, m2, RelationshipType.Calls);
        var result = _explorer.FindIncomingCallsRecursive(m1.Id);
        Assert.That(result.Elements, Is.EquivalentTo([m2, m3]));
        Assert.That(result.Relationships.Count(), Is.EqualTo(2));
    }

    [Test]
    public void FindOutgoingRelationships_ReturnsAllTargets()
    {
        var cls = _graph.CreateClass("Cls");
        var m1 = _graph.CreateMethod("M1", cls);
        var m2 = _graph.CreateMethod("M2", cls);
        Rel(m1, m2, RelationshipType.Calls);
        Rel(m1, m2, RelationshipType.Uses);
        var result = _explorer.FindOutgoingRelationships(m1.Id);
        Assert.That(result.Elements, Is.EquivalentTo([m2, m2])); // duplicates allowed
        Assert.That(result.Relationships.Count(), Is.EqualTo(2));
    }

    [Test]
    public void FindIncomingRelationships_ReturnsAllSources()
    {
        var cls = _graph.CreateClass("Cls");
        var m1 = _graph.CreateMethod("M1", cls);
        var m2 = _graph.CreateMethod("M2", cls);
        Rel(m2, m1, RelationshipType.Calls);
        Rel(m2, m1, RelationshipType.Uses);
        var result = _explorer.FindIncomingRelationships(m1.Id);
        Assert.That(result.Elements, Is.EquivalentTo([m2, m2]));
        Assert.That(result.Relationships.Count(), Is.EqualTo(2));
    }

    [Test]
    public void FindAllRelationships_FiltersByIdSet()
    {
        var cls = _graph.CreateClass("Cls");
        var a = _graph.CreateMethod("A", cls);
        var b = _graph.CreateMethod("B", cls);
        var c = _graph.CreateMethod("C", cls);
        var r1 = Rel(a, b, RelationshipType.Calls);
        Rel(b, c, RelationshipType.Calls);
        var set = new HashSet<string> { a.Id, b.Id }; // only r1 qualifies
        var rels = _explorer.FindAllRelationships(set).ToList();
        Assert.That(rels, Is.EquivalentTo([r1]));
    }

    [Test]
    public void FindAllRelationshipsDeep_FindsRelationshipsBetweenDescendantsOfGivenRoots()
    {
        var classA = _graph.CreateClass("ClassA");
        var classB = _graph.CreateClass("ClassB");
        var methodA = _graph.CreateMethod("MethodA", classA);
        var methodB = _graph.CreateMethod("MethodB", classB);
        var callAtoB = Rel(methodA, methodB, RelationshipType.Calls);
        var callBtoA = Rel(methodB, methodA, RelationshipType.Calls);

        // Only the two classes are "on canvas"; neither method is known yet.
        var roots = new HashSet<string> { classA.Id, classB.Id };
        var result = _explorer.FindAllRelationshipsDeep(roots);

        Assert.Multiple(() =>
        {
            Assert.That(result.Relationships, Is.EquivalentTo(new[] { callAtoB, callBtoA }));
            Assert.That(result.Elements.Select(e => e.Id), Is.EquivalentTo([methodA.Id, methodB.Id, classA.Id, classB.Id]));
        });
    }

    [Test]
    public void FindAllRelationshipsDeep_IgnoresRelationshipsOutsideGivenRoots()
    {
        var classA = _graph.CreateClass("ClassA");
        var classB = _graph.CreateClass("ClassB");
        var classC = _graph.CreateClass("ClassC");
        var methodA = _graph.CreateMethod("MethodA", classA);
        var methodC = _graph.CreateMethod("MethodC", classC);
        Rel(methodA, methodC, RelationshipType.Calls);

        // ClassC is not among the roots, so the call to/from it must not show up.
        var roots = new HashSet<string> { classA.Id, classB.Id };
        var result = _explorer.FindAllRelationshipsDeep(roots);

        Assert.That(result.Relationships, Is.Empty);
    }

    [Test]
    public void FindAllRelationshipsDeep_FillsHierarchyBetweenRootsAndFoundElements()
    {
        // Two assemblies, each several levels deep, with a method in one calling a method in the other.
        var asmA = _graph.CreateAssembly("AsmA");
        var nsA = _graph.CreateNamespace("NsA", asmA);
        var classA = _graph.CreateClass("ClassA", nsA);
        var methodA = _graph.CreateMethod("MethodA", classA);

        var asmB = _graph.CreateAssembly("AsmB");
        var nsB = _graph.CreateNamespace("NsB", asmB);
        var classB = _graph.CreateClass("ClassB", nsB);
        var methodB = _graph.CreateMethod("MethodB", classB);

        var call = Rel(methodA, methodB, RelationshipType.Calls);

        // Only the two assemblies are on canvas; everything below is unknown.
        var roots = new HashSet<string> { asmA.Id, asmB.Id };
        var result = _explorer.FindAllRelationshipsDeep(roots);

        Assert.Multiple(() =>
        {
            Assert.That(result.Relationships, Is.EquivalentTo(new[] { call }));

            // The methods themselves plus the namespaces and classes connecting them to their
            // (already known) assembly must be included
            Assert.That(result.Elements.Select(e => e.Id), Is.EquivalentTo(
                new[] { nsA.Id, classA.Id, methodA.Id, nsB.Id, classB.Id, methodB.Id, asmA.Id, asmB.Id }));
        });
    }

    /// <summary>
    ///     Nested/overlapping roots: a class and one of its own methods are both selected.
    ///     The default "complete deep" command selects every element on the canvas, so a
    ///     container and its children are roots at the same time - this is the normal case,
    ///     not an edge case.
    ///     An element that is a root in its own right must be treated as distinct from the
    ///     outer root it also sits in. Therefore, MethodA1 -> MethodA2 counts as crossing
    ///     (from the MethodA1 root into the ClassA root) even though both methods live in
    ///     ClassA. Without this, an edge from a separately shown child would be swallowed
    ///     as "internal" and never surface.
    /// </summary>
    [Test]
    public void FindAllRelationshipsDeep_WithNestedRoots_ReportsEdgeFromInnerRootToItsSibling()
    {
        var classA = _graph.CreateClass("ClassA");
        var methodA1 = _graph.CreateMethod("MethodA1", classA);
        var methodA2 = _graph.CreateMethod("MethodA2", classA);
        var call = Rel(methodA1, methodA2, RelationshipType.Calls);

        // ClassA and its own MethodA1 are both roots (MethodA1 sits inside ClassA's subtree).
        var roots = new HashSet<string> { classA.Id, methodA1.Id };
        var result = _explorer.FindAllRelationshipsDeep(roots);

        Assert.Multiple(() =>
        {
            Assert.That(result.Relationships, Is.EquivalentTo(new[] { call }));
            Assert.That(result.Elements.Select(e => e.Id),
                Is.EquivalentTo([classA.Id, methodA1.Id, methodA2.Id]));
        });
    }

    /// <summary>
    ///     A relationship between two descendants is internal - it crosses the boundary in
    ///     neither direction and would otherwise be reported as outgoing AND incoming at once.
    /// </summary>
    [Test]
    public void FindOutgoingRelationshipsDeep_OmitsInternalRelationships()
    {
        var cls = _graph.CreateClass("Cls");
        var m1 = _graph.CreateMethod("M1", cls);
        var m2 = _graph.CreateMethod("M2", cls);
        Rel(m1, m2, RelationshipType.Calls);

        var result = _explorer.FindOutgoingRelationshipsDeep(cls.Id);

        Assert.That(result.Relationships, Is.Empty);
        Assert.That(result.Elements.Select(e => e.Id), Is.EquivalentTo([cls.Id]));
    }

    [Test]
    public void FindIncomingRelationshipsDeep_OmitsInternalRelationships()
    {
        var cls = _graph.CreateClass("Cls");
        var m1 = _graph.CreateMethod("M1", cls);
        var m2 = _graph.CreateMethod("M2", cls);
        Rel(m2, m1, RelationshipType.Calls);

        var result = _explorer.FindIncomingRelationshipsDeep(cls.Id);

        Assert.That(result.Relationships, Is.Empty);
        Assert.That(result.Elements.Select(e => e.Id), Is.EquivalentTo([cls.Id]));
    }

    [Test]
    public void FindFullInheritanceTree_ReturnsBaseAndDerived()
    {
        var baseCls = _graph.CreateClass("Base");
        var derived1 = _graph.CreateClass("D1");
        var derived2 = _graph.CreateClass("D2");
        Rel(derived1, baseCls, RelationshipType.Inherits);
        Rel(derived2, baseCls, RelationshipType.Inherits);
        var result = _explorer.FindFullInheritanceTree(baseCls.Id);
        Assert.That(result.Elements, Is.EquivalentTo([baseCls, derived1, derived2]));
        Assert.That(result.Relationships.Count(), Is.EqualTo(2));
    }

    [Test]
    public void FindSpecializations_ReturnsImplementorsAndOverrides()
    {
        var iface = _graph.CreateInterface("I");
        var impl = _graph.CreateClass("Impl");
        Rel(impl, iface, RelationshipType.Implements);
        var result = _explorer.FindSpecializations(iface.Id);
        Assert.That(result.Elements, Is.EquivalentTo([impl]));
        Assert.That(result.Relationships.Count(), Is.EqualTo(1));
    }

    [Test]
    public void FindAbstractions_ReturnsInterfacesAndBases()
    {
        var iface = _graph.CreateInterface("I");
        var impl = _graph.CreateClass("Impl");
        Rel(impl, iface, RelationshipType.Implements);
        var result = _explorer.FindAbstractions(impl.Id);
        Assert.That(result.Elements, Is.EquivalentTo([iface]));
        Assert.That(result.Relationships.Count(), Is.EqualTo(1));
    }

    [Test]
    public void FollowIncomingCallsHeuristically_RestrictsSideHierarchy()
    {
        var baseCls = _graph.CreateClass("Base");
        var s1 = _graph.CreateClass("S1");
        var s2 = _graph.CreateClass("S2");
        Rel(s1, baseCls, RelationshipType.Inherits);
        Rel(s2, baseCls, RelationshipType.Inherits);

        var mStart = _graph.CreateMethod("S1_M", s1);
        var callerAllowed = _graph.CreateMethod("S1_Caller", s1);
        var callerBase = _graph.CreateMethod("Base_Caller", baseCls);
        var callerForbidden = _graph.CreateMethod("S2_Caller", s2);

        Rel(callerAllowed, mStart, RelationshipType.Calls, RelationshipAttribute.IsInstanceCall);
        Rel(callerBase, mStart, RelationshipType.Calls);
        Rel(callerForbidden, mStart, RelationshipType.Calls);

        var result = _explorer.FollowIncomingCallsHeuristically(mStart.Id);
        var ids = result.Elements.Select(e => e.Id).ToHashSet();
        Assert.That(ids.Contains(callerAllowed.Id), Is.True);
        Assert.That(ids.Contains(callerBase.Id), Is.True);
        Assert.That(ids.Contains(callerForbidden.Id), Is.False, "Side hierarchy call should be excluded");
    }

    [Test]
    public void FollowIncomingCallsHeuristically_ExcludesThisCallFromSideHierarchy()
    {
        // this.M() in a side hierarchy dispatches to the runtime type of "this",
        // which is always inside that side hierarchy. It can never reach S1_M.
        var baseCls = _graph.CreateClass("Base");
        var s1 = _graph.CreateClass("S1");
        var s2 = _graph.CreateClass("S2");
        Rel(s1, baseCls, RelationshipType.Inherits);
        Rel(s2, baseCls, RelationshipType.Inherits);

        var baseM = _graph.CreateMethod("Base_M", baseCls);
        var mStart = _graph.CreateMethod("S1_M", s1);
        Rel(mStart, baseM, RelationshipType.Overrides);

        var thisCaller = _graph.CreateMethod("S2_ThisCaller", s2);
        Rel(thisCaller, baseM, RelationshipType.Calls, RelationshipAttribute.IsThisCall);

        var baseCaller = _graph.CreateMethod("Base_Caller", baseCls);
        Rel(baseCaller, baseM, RelationshipType.Calls);

        var result = _explorer.FollowIncomingCallsHeuristically(mStart.Id);
        var ids = result.Elements.Select(e => e.Id).ToHashSet();
        Assert.That(ids.Contains(baseCaller.Id), Is.True, "Implicit call within own hierarchy must stay");
        Assert.That(ids.Contains(thisCaller.Id), Is.False, "this-call from side hierarchy cannot dispatch to S1_M");
    }

    [Test]
    public void FollowIncomingCallsHeuristically_KeepsHierarchyRestrictionAfterStaticCall()
    {
        // Target is reached via a static call from the virtual method WorkerA_Work.
        // Implicit calls to WorkerBase_Work from the sibling WorkerB can never
        // dispatch to WorkerA_Work and must be excluded.
        var util = _graph.CreateClass("Util");
        var target = _graph.CreateMethod("Util_Log", util);

        var workerBase = _graph.CreateClass("WorkerBase");
        var workerA = _graph.CreateClass("WorkerA");
        var workerB = _graph.CreateClass("WorkerB");
        Rel(workerA, workerBase, RelationshipType.Inherits);
        Rel(workerB, workerBase, RelationshipType.Inherits);

        var baseWork = _graph.CreateMethod("WorkerBase_Work", workerBase);
        var aWork = _graph.CreateMethod("WorkerA_Work", workerA);
        Rel(aWork, baseWork, RelationshipType.Overrides);
        Rel(aWork, target, RelationshipType.Calls, RelationshipAttribute.IsStaticCall);

        var drive = _graph.CreateMethod("WorkerBase_Drive", workerBase);
        Rel(drive, baseWork, RelationshipType.Calls);

        var bOther = _graph.CreateMethod("WorkerB_Other", workerB);
        Rel(bOther, baseWork, RelationshipType.Calls);

        var result = _explorer.FollowIncomingCallsHeuristically(target.Id);
        var ids = result.Elements.Select(e => e.Id).ToHashSet();
        Assert.That(ids.Contains(drive.Id), Is.True, "Implicit call within own hierarchy must stay");
        Assert.That(ids.Contains(bOther.Id), Is.False, "Implicit call from sibling cannot dispatch to WorkerA_Work");
    }

    [Test]
    public void FollowIncomingCallsHeuristically_FollowsChainThroughProperty()
    {
        var repo = _graph.CreateClass("Repo");
        var compute = _graph.CreateMethod("Repo_Compute", repo);

        var facade = _graph.CreateClass("Facade");
        var valueProp = _graph.CreateProperty("Facade_Value", facade);
        Rel(valueProp, compute, RelationshipType.Calls, RelationshipAttribute.IsInstanceCall);

        var client = _graph.CreateClass("Client");
        var consume = _graph.CreateMethod("Client_Consume", client);
        Rel(consume, valueProp, RelationshipType.Calls, RelationshipAttribute.IsInstanceCall);

        var result = _explorer.FollowIncomingCallsHeuristically(compute.Id);
        var ids = result.Elements.Select(e => e.Id).ToHashSet();
        Assert.That(ids.Contains(valueProp.Id), Is.True);
        Assert.That(ids.Contains(consume.Id), Is.True, "Chain must continue through the property getter");
    }

    [Test]
    public void FollowIncomingCallsHeuristically_PublisherSideIsNotFilteredBySubscriberHierarchy()
    {
        // Subscriber and Publisher share a base class, so the start context forbids Publisher.
        // Raising an event dispatches via delegate; the implicit call Trigger -> Raise on the
        // publisher side is a real origin and must not be filtered.
        var baseCls = _graph.CreateClass("Base");
        var sub = _graph.CreateClass("Subscriber");
        var pub = _graph.CreateClass("Publisher");
        Rel(sub, baseCls, RelationshipType.Inherits);
        Rel(pub, baseCls, RelationshipType.Inherits);

        var onChanged = _graph.CreateMethod("Subscriber_OnChanged", sub);
        var changed = _graph.CreateEvent("Publisher_Changed", pub);
        Rel(onChanged, changed, RelationshipType.Handles);

        var raise = _graph.CreateMethod("Publisher_Raise", pub);
        Rel(raise, changed, RelationshipType.Invokes);

        var trigger = _graph.CreateMethod("Publisher_Trigger", pub);
        Rel(trigger, raise, RelationshipType.Calls);

        var result = _explorer.FollowIncomingCallsHeuristically(onChanged.Id);
        var ids = result.Elements.Select(e => e.Id).ToHashSet();
        Assert.That(ids.Contains(raise.Id), Is.True);
        Assert.That(ids.Contains(trigger.Id), Is.True,
            "The implicit call on the publisher side must not be filtered by the subscriber's hierarchy");
    }

    [Test]
    public void FollowIncomingCallsHeuristically_DefaultInterfaceMethodCallerIsNotFiltered()
    {
        // IBase is implemented by Base and therefore part of the expanded hierarchy.
        // An implicit call from a default interface method can dispatch to any implementing
        // class, including S1, and must not be filtered.
        var iface = _graph.CreateInterface("IBase");
        var baseCls = _graph.CreateClass("Base");
        var s1 = _graph.CreateClass("S1");
        var s2 = _graph.CreateClass("S2");
        Rel(baseCls, iface, RelationshipType.Implements);
        Rel(s1, baseCls, RelationshipType.Inherits);
        Rel(s2, baseCls, RelationshipType.Inherits);

        var baseM = _graph.CreateMethod("Base_M", baseCls);
        var mStart = _graph.CreateMethod("S1_M", s1);
        Rel(mStart, baseM, RelationshipType.Overrides);

        var dimCaller = _graph.CreateMethod("IBase_DefaultMethod", iface);
        Rel(dimCaller, baseM, RelationshipType.Calls);

        var sideCaller = _graph.CreateMethod("S2_Caller", s2);
        Rel(sideCaller, baseM, RelationshipType.Calls);

        var result = _explorer.FollowIncomingCallsHeuristically(mStart.Id);
        var ids = result.Elements.Select(e => e.Id).ToHashSet();
        Assert.That(ids.Contains(sideCaller.Id), Is.False, "Implicit call from sibling class is still filtered");
        Assert.That(ids.Contains(dimCaller.Id), Is.True,
            "A default interface method may execute on any implementer, including S1");
    }

    [Test]
    public void FollowIncomingCallsHeuristically_ReprocessesElementWithLessRestrictiveContext()
    {
        // Base_Helper is reached twice with different contexts:
        //   1. Via the abstraction walk: start -> Overrides -> Base_Target -> caller Base_Helper.
        //      This context forbids the sibling class Right, so Right_X is blocked.
        //   2. Via the event invoker path: start -> caller Base_OnRaised (instance call resets
        //      the context) -> Handles -> Base_Raised -> Invokes -> Base_Helper.
        //      This context has no restrictions.
        // The priorities guarantee that the restrictive path arrives first. Right_X is a real
        // origin (X -> Helper -> raises event -> handler calls the start) and must be found
        // regardless of the processing order (union over all paths).
        var baseCls = _graph.CreateClass("Base");
        var left = _graph.CreateClass("Left");
        var right = _graph.CreateClass("Right");
        Rel(left, baseCls, RelationshipType.Inherits);
        Rel(right, baseCls, RelationshipType.Inherits);

        var baseTarget = _graph.CreateMethod("Base_Target", baseCls);
        var startTarget = _graph.CreateMethod("Left_Target", left);
        Rel(startTarget, baseTarget, RelationshipType.Overrides);

        var helper = _graph.CreateMethod("Base_Helper", baseCls);
        Rel(helper, baseTarget, RelationshipType.Calls);

        var raised = _graph.CreateEvent("Base_Raised", baseCls);
        Rel(helper, raised, RelationshipType.Invokes);

        var onRaised = _graph.CreateMethod("Base_OnRaised", baseCls);
        Rel(onRaised, raised, RelationshipType.Handles);
        Rel(onRaised, startTarget, RelationshipType.Calls, RelationshipAttribute.IsInstanceCall);

        var x = _graph.CreateMethod("Right_X", right);
        Rel(x, helper, RelationshipType.Calls);

        var result = _explorer.FollowIncomingCallsHeuristically(startTarget.Id);
        var ids = result.Elements.Select(e => e.Id).ToHashSet();
        Assert.That(ids.Contains(helper.Id), Is.True);
        Assert.That(ids.Contains(x.Id), Is.True,
            "Right_X is a real origin via the event path and must survive the context race");
    }

    [Test]
    public void FollowIncomingCallsHeuristically_HandlesEvents()
    {
        var cls = _graph.CreateClass("Cls");
        var evt = _graph.CreateEvent("Evt", cls);
        var handler = _graph.CreateMethod("Handler", cls);
        Rel(handler, evt, RelationshipType.Handles);
        var raiser = _graph.CreateMethod("Raiser", cls);
        Rel(raiser, evt, RelationshipType.Invokes);
        var result = _explorer.FollowIncomingCallsHeuristically(handler.Id);
        var ids = result.Elements.Select(e => e.Id).ToHashSet();
        Assert.That(ids.Contains(evt.Id), Is.True);
        Assert.That(ids.Contains(raiser.Id), Is.True);
    }

    [Test]
    public void FindOutgoingRelationships_EmptyForUnknownId()
    {
        var result = _explorer.FindOutgoingRelationships("Unknown");
        Assert.That(result.Elements, Is.Empty);
        Assert.That(result.Relationships, Is.Empty);
    }

    [Test]
    public void FindIncomingCalls_ReturnsEmptyForUnknownId()
    {
        var result = _explorer.FindIncomingCalls("Unknown");
        Assert.That(result.Elements, Is.Empty);
        Assert.That(result.Relationships, Is.Empty);
    }

    [Test]
    public void FindFullInheritanceTree_ReturnsEmptyForUnknownId()
    {
        var result = _explorer.FindFullInheritanceTree("Unknown");
        Assert.That(result.Elements, Is.Empty);
        Assert.That(result.Relationships, Is.Empty);
    }

    private CodeGraph CanvasWith(IEnumerable<CodeElement> nodes, params Relationship[] relationships)
    {
        var canvas = new CodeGraph();
        foreach (var node in nodes)
        {
            canvas.IntegrateCodeElementFromOriginal(node);
        }

        foreach (var rel in relationships)
        {
            canvas.Nodes[rel.SourceId].Relationships.Add(rel.Clone());
        }

        return canvas;
    }

    [Test]
    public void CountMissingNeighbors_CountsIncomingAndOutgoingSeparately_AndDeduplicates()
    {
        var cls = _graph.CreateClass("Cls");
        var focus = _graph.CreateMethod("Focus", cls);
        var caller1 = _graph.CreateMethod("Caller1", cls);
        var caller2 = _graph.CreateMethod("Caller2", cls);
        var callee = _graph.CreateMethod("Callee", cls);
        var field = _graph.CreateField("Field", cls);
        var dto = _graph.CreateClass("Dto");

        // Two edges from the same caller count as one missing incoming neighbor.
        Rel(caller1, focus, RelationshipType.Calls);
        Rel(caller1, focus, RelationshipType.Uses);
        Rel(caller2, focus, RelationshipType.Calls);

        // Two edges to the same callee count as one missing outgoing neighbor; field and dto add two more.
        Rel(focus, callee, RelationshipType.Calls);
        Rel(focus, callee, RelationshipType.Uses);
        Rel(focus, field, RelationshipType.Uses);
        Rel(focus, dto, RelationshipType.Creates);

        var canvas = CanvasWith([focus]);
        var counts = _explorer.CountMissingNeighbors(canvas, [focus.Id]);

        Assert.That(counts, Contains.Key(focus.Id));
        Assert.That(counts[focus.Id], Is.EqualTo(new MissingNeighborCount(Incoming: 2, Outgoing: 3)));
    }

    [Test]
    public void CountMissingNeighbors_IgnoresConnectedNeighborsAndSelfLoops()
    {
        var cls = _graph.CreateClass("Cls");
        var focus = _graph.CreateMethod("Focus", cls);
        var presentCaller = _graph.CreateMethod("PresentCaller", cls);
        var presentCallee = _graph.CreateMethod("PresentCallee", cls);

        var rIn = Rel(presentCaller, focus, RelationshipType.Calls);
        var rOut = Rel(focus, presentCallee, RelationshipType.Calls);
        Rel(focus, focus, RelationshipType.Calls); // recursion (self-loop)

        var canvas = CanvasWith([focus, presentCaller, presentCallee], rIn, rOut);
        var counts = _explorer.CountMissingNeighbors(canvas, [focus.Id]);

        Assert.That(counts, Is.Empty);
    }

    [Test]
    public void CountMissingNeighbors_CountsUnconnectedEdgeBetweenPresentNodes()
    {
        var cls = _graph.CreateClass("Cls");
        var prop = _graph.CreateProperty("ShowMissingNeighbors", cls);
        var setter = _graph.CreatePropertyAccessor("set_ShowMissingNeighbors", prop);
        var helper = _graph.CreateMethod("OnPropertyChanged", cls);

        // Setter references its own property via nameof(...) plus calls a helper.
        var rNameof = Rel(setter, prop, RelationshipType.Uses);
        Rel(setter, helper, RelationshipType.Calls);

        // Both setter and property are on the canvas, but without the edge between them yet.
        var canvasWithoutEdge = CanvasWith([setter, prop]);
        var beforeEdge = _explorer.CountMissingNeighbors(canvasWithoutEdge, [setter.Id, prop.Id]);

        // Once the edge is added (e.g. via Complete Relationships or Explore Neighbors),
        // the property has 0 missing incoming and the setter drops from 2 to 1.
        var canvasWithEdge = CanvasWith([setter, prop], rNameof);
        var afterEdge = _explorer.CountMissingNeighbors(canvasWithEdge, [setter.Id, prop.Id]);

        Assert.Multiple(() =>
        {
            Assert.That(beforeEdge[setter.Id], Is.EqualTo(new MissingNeighborCount(Incoming: 0, Outgoing: 2)));
            Assert.That(beforeEdge[prop.Id], Is.EqualTo(new MissingNeighborCount(Incoming: 1, Outgoing: 0)));

            Assert.That(afterEdge[setter.Id], Is.EqualTo(new MissingNeighborCount(Incoming: 0, Outgoing: 1)));
            Assert.That(afterEdge, Does.Not.ContainKey(prop.Id));
        });
    }

    [Test]
    public void CountMissingNeighbors_TreatsNeighborAsConnectedWhenAnyVisibleDependencyEdgeIsPresent()
    {
        var cls = _graph.CreateClass("Cls");
        var a = _graph.CreateMethod("A", cls);
        var b = _graph.CreateMethod("B", cls);

        var rCall = Rel(a, b, RelationshipType.Calls);
        Rel(a, b, RelationshipType.Uses);

        // Only the Calls edge was added (e.g. Find Outgoing Calls): B is already connected to A.
        var canvas = CanvasWith([a, b], rCall);
        var counts = _explorer.CountMissingNeighbors(canvas, [a.Id, b.Id]);

        Assert.That(counts, Is.Empty);
    }

    [Test]
    public void CountMissingNeighbors_ExcludesHandlesContainmentAndBundled()
    {
        var cls = _graph.CreateClass("Cls");
        var handler = _graph.CreateMethod("Handler", cls);
        var evt = _graph.CreateEvent("Clicked", cls);
        var caller = _graph.CreateMethod("Caller", cls);

        Rel(handler, evt, RelationshipType.Handles);
        Rel(cls, handler, RelationshipType.Containment);
        Rel(caller, handler, RelationshipType.Bundled);

        var canvas = CanvasWith([handler]);
        var counts = _explorer.CountMissingNeighbors(canvas, [handler.Id]);

        Assert.That(counts, Is.Empty);
    }

    [Test]
    public void CountMissingNeighbors_ExcludesExternalNodesAndExternalNeighbors()
    {
        var cls = _graph.CreateClass("Cls");
        var focus = _graph.CreateMethod("Focus", cls);
        var extMethod = _graph.CreateExternalMethod("Console.WriteLine");
        var extType = _graph.CreateExternalClass("System.String");
        var internalCaller = _graph.CreateMethod("InternalCaller", cls);

        Rel(focus, extMethod, RelationshipType.Calls);
        Rel(focus, extType, RelationshipType.Uses);
        Rel(internalCaller, extMethod, RelationshipType.Calls);

        var canvas = CanvasWith([focus, extMethod]);
        var counts = _explorer.CountMissingNeighbors(canvas, [focus.Id, extMethod.Id]);

        Assert.That(counts, Is.Empty);
    }

    [Test]
    public void CountMissingNeighbors_ReportsForTypesAndMembers_ExcludesContainersAndOther()
    {
        var asm = _graph.CreateAssembly("Asm");
        var ns = _graph.CreateNamespace("Ns", asm);
        var cls = _graph.CreateClass("Cls", ns);
        var baseCls = _graph.CreateClass("BaseCls", ns);
        var iface = _graph.CreateInterface("IFoo", ns);
        var field = _graph.CreateField("F", cls);
        var evt = _graph.CreateEvent("E", cls);
        var prop = _graph.CreateProperty("P", cls);
        var getter = _graph.CreatePropertyAccessor("get_P", prop);
        var other = _graph.CreateOther("Other", ns);
        var caller = _graph.CreateMethod("Caller", cls);
        var target = _graph.CreateMethod("Target", cls);

        // Excluded node types with direct dependencies: must still be omitted.
        Rel(asm, baseCls, RelationshipType.Uses);
        Rel(ns, baseCls, RelationshipType.Uses);
        Rel(other, baseCls, RelationshipType.Uses);

        // Included types and members (including Property itself, e.g. nameof / type / initializer): must be reported.
        Rel(cls, baseCls, RelationshipType.Inherits);
        Rel(cls, iface, RelationshipType.Implements);
        Rel(caller, field, RelationshipType.Uses);
        Rel(caller, evt, RelationshipType.Invokes);
        Rel(caller, prop, RelationshipType.Uses); // e.g. nameof(P)
        Rel(prop, baseCls, RelationshipType.Uses); // e.g. property type
        Rel(caller, getter, RelationshipType.Calls);
        Rel(getter, target, RelationshipType.Calls);

        var canvas = CanvasWith([asm, ns, cls, field, evt, prop, getter, other]);
        var counts = _explorer.CountMissingNeighbors(canvas, canvas.Nodes.Keys);

        Assert.Multiple(() =>
        {
            Assert.That(counts, Does.Not.ContainKey(asm.Id));
            Assert.That(counts, Does.Not.ContainKey(ns.Id));
            Assert.That(counts, Does.Not.ContainKey(other.Id));

            Assert.That(counts[cls.Id], Is.EqualTo(new MissingNeighborCount(Incoming: 0, Outgoing: 2)));
            Assert.That(counts[field.Id], Is.EqualTo(new MissingNeighborCount(Incoming: 1, Outgoing: 0)));
            Assert.That(counts[evt.Id], Is.EqualTo(new MissingNeighborCount(Incoming: 1, Outgoing: 0)));
            Assert.That(counts[prop.Id], Is.EqualTo(new MissingNeighborCount(Incoming: 1, Outgoing: 1)));
            Assert.That(counts[getter.Id], Is.EqualTo(new MissingNeighborCount(Incoming: 1, Outgoing: 1)));
        });
    }

    [Test]
    public void CountMissingNeighbors_RespectsVisibilityFilters()
    {
        var cls = _graph.CreateClass("Cls");
        var focus = _graph.CreateMethod("Focus", cls);
        var callee = _graph.CreateMethod("Callee", cls);
        var field = _graph.CreateField("Field", cls);
        var caller = _graph.CreateMethod("Caller", cls);

        Rel(focus, callee, RelationshipType.Calls);
        Rel(focus, field, RelationshipType.Uses);
        Rel(caller, focus, RelationshipType.Uses);

        var canvas = CanvasWith([focus]);
        var counts = _explorer.CountMissingNeighbors(
            canvas,
            [focus.Id],
            isElementVisible: e => e.ElementType != CodeElementType.Field,
            isRelationshipVisible: r => r.Type != RelationshipType.Uses);

        Assert.That(counts[focus.Id], Is.EqualTo(new MissingNeighborCount(Incoming: 0, Outgoing: 1)));
    }

    [Test]
    public void InvalidateIndex_RebuildsReverseLookupAfterGraphMutation()
    {
        var cls = _graph.CreateClass("Cls");
        var focus = _graph.CreateMethod("Focus", cls);
        var caller1 = _graph.CreateMethod("Caller1", cls);
        var caller2 = _graph.CreateMethod("Caller2", cls);

        var r1 = Rel(caller1, focus, RelationshipType.Calls);
        var canvas = CanvasWith([focus]);

        // Warm the reverse index.
        var initial = _explorer.CountMissingNeighbors(canvas, [focus.Id]);
        Assert.That(initial[focus.Id], Is.EqualTo(new MissingNeighborCount(Incoming: 1, Outgoing: 0)));

        // Simulate virtual refactoring: delete r1 and add a call from caller2.
        _graph.DeleteRelationships([r1]);
        Rel(caller2, focus, RelationshipType.Calls);
        _explorer.InvalidateIndex();

        var afterCounts = _explorer.CountMissingNeighbors(canvas, [focus.Id]);
        var afterIncoming = _explorer.FindIncomingRelationships(focus.Id);

        Assert.Multiple(() =>
        {
            Assert.That(afterCounts[focus.Id], Is.EqualTo(new MissingNeighborCount(Incoming: 1, Outgoing: 0)));
            Assert.That(afterIncoming.Elements.Select(e => e.Id), Is.EquivalentTo([caller2.Id]));
        });
    }

    [Test]
    public void FindIncomingRelationships_WithAllowedTypes_FiltersStrictlyByRelationshipType()
    {
        var target = _graph.CreateClass("Target");
        var creator = _graph.CreateMethod("CreateTarget", _graph.CreateClass("Factory"));
        var user = _graph.CreateMethod("UseTarget", _graph.CreateClass("Consumer"));
        var derived = _graph.CreateClass("Derived");

        var createRel = Rel(creator, target, RelationshipType.Creates);
        Rel(creator, target, RelationshipType.Uses);
        Rel(user, target, RelationshipType.Uses);
        Rel(derived, target, RelationshipType.Inherits);

        var createsOnly = _explorer.FindIncomingRelationships(target.Id, new HashSet<RelationshipType> { RelationshipType.Creates });
        var createsAndInherits = _explorer.FindIncomingRelationships(target.Id,
            new HashSet<RelationshipType> { RelationshipType.Creates, RelationshipType.Inherits });
        var callsOnly = _explorer.FindIncomingRelationships(target.Id, new HashSet<RelationshipType> { RelationshipType.Calls });

        Assert.Multiple(() =>
        {
            Assert.That(createsOnly.Elements.Select(e => e.Id), Is.EquivalentTo([creator.Id]));
            Assert.That(createsOnly.Relationships, Is.EquivalentTo([createRel]));
            Assert.That(createsAndInherits.Elements.Select(e => e.Id), Is.EquivalentTo([creator.Id, derived.Id]));
            Assert.That(callsOnly.Elements, Is.Empty);
            Assert.That(callsOnly.Relationships, Is.Empty);
        });
    }

    [Test]
    public void FindOutgoingRelationships_WithAllowedTypes_FiltersStrictlyByRelationshipType()
    {
        var cls = _graph.CreateClass("Cls");
        var source = _graph.CreateMethod("Run", cls);
        var created = _graph.CreateClass("Product");
        var callee = _graph.CreateMethod("Helper", cls);

        var createRel = Rel(source, created, RelationshipType.Creates);
        Rel(source, created, RelationshipType.Uses);
        Rel(source, callee, RelationshipType.Calls);

        var createsOnly = _explorer.FindOutgoingRelationships(source.Id, new HashSet<RelationshipType> { RelationshipType.Creates });

        Assert.Multiple(() =>
        {
            Assert.That(createsOnly.Elements.Select(e => e.Id), Is.EquivalentTo([created.Id]));
            Assert.That(createsOnly.Relationships, Is.EquivalentTo([createRel]));
        });
    }

    [Test]
    public void SummarizeIncomingRelationships_CountsMissingPerType_AndTracksDifferentEdgeTypesSeparately()
    {
        var target = _graph.CreateClass("Target");
        var factory = _graph.CreateClass("Factory");
        var creator1 = _graph.CreateMethod("Create1", factory);
        var creator2 = _graph.CreateMethod("Create2", factory);
        var userOnly = _graph.CreateMethod("UseOnly", factory);

        // creator1 has two Creates edges (must deduplicate to 1) AND one Uses edge.
        var c1CreateA = Rel(creator1, target, RelationshipType.Creates);
        Rel(creator1, target, RelationshipType.Creates);
        Rel(creator1, target, RelationshipType.Uses);
        Rel(creator2, target, RelationshipType.Creates);
        Rel(userOnly, target, RelationshipType.Uses);

        // Canvas already contains target, creator1, and the Creates edge from creator1,
        // but NOT creator1's Uses edge, and neither creator2 nor userOnly.
        var canvas = CanvasWith([target, creator1], [c1CreateA]);
        var summary = _explorer.SummarizeIncomingRelationships(canvas, target.Id);

        Assert.Multiple(() =>
        {
            // All 3 distinct neighbors still have at least one missing incoming relationship:
            // creator1 is missing Uses, creator2 is missing Creates, userOnly is missing Uses.
            Assert.That(summary.TotalNeighbors, Is.EqualTo(3));
            Assert.That(summary.MissingNeighbors, Is.EqualTo(3));
            Assert.That(summary.ByType, Is.EqualTo(new[]
            {
                new RelationshipTypeCount(RelationshipType.Creates, TotalNeighbors: 2, MissingNeighbors: 1),
                new RelationshipTypeCount(RelationshipType.Uses, TotalNeighbors: 2, MissingNeighbors: 2)
            }));
        });
    }

    [Test]
    public void SummarizeIncomingRelationships_ReportsZeroMissingWhenAllEdgesAlreadyOnCanvas()
    {
        var target = _graph.CreateClass("Target");
        var creator = _graph.CreateMethod("Create", _graph.CreateClass("Factory"));
        var rel = Rel(creator, target, RelationshipType.Creates);

        var canvas = CanvasWith([target, creator], [rel]);
        var summary = _explorer.SummarizeIncomingRelationships(canvas, target.Id);

        Assert.Multiple(() =>
        {
            Assert.That(summary.TotalNeighbors, Is.EqualTo(1));
            Assert.That(summary.MissingNeighbors, Is.EqualTo(0));
            Assert.That(summary.ByType, Is.EqualTo(new[]
            {
                new RelationshipTypeCount(RelationshipType.Creates, TotalNeighbors: 1, MissingNeighbors: 0)
            }));
        });
    }

    [Test]
    public void SummarizeRelationships_IncludesHandlesAndExternal_ExcludesSelfLoopsContainmentAndBundled()
    {
        var cls = _graph.CreateClass("Cls");
        var ev = _graph.CreateEvent("Clicked", cls);
        var handler = _graph.CreateMethod("OnClicked", cls);
        var extBase = _graph.CreateExternalClass("ExternalBase");

        Rel(handler, ev, RelationshipType.Handles);
        Rel(ev, ev, RelationshipType.Uses); // self-loop
        Rel(cls, ev, RelationshipType.Containment);
        Rel(cls, ev, RelationshipType.Bundled);
        Rel(cls, extBase, RelationshipType.Inherits);

        var canvas = CanvasWith([cls, ev]);
        var evIncoming = _explorer.SummarizeIncomingRelationships(canvas, ev.Id);
        var clsOutgoing = _explorer.SummarizeOutgoingRelationships(canvas, cls.Id);

        Assert.Multiple(() =>
        {
            Assert.That(evIncoming.ByType, Is.EqualTo(new[]
            {
                new RelationshipTypeCount(RelationshipType.Handles, TotalNeighbors: 1, MissingNeighbors: 1)
            }));
            Assert.That(clsOutgoing.ByType, Is.EqualTo(new[]
            {
                new RelationshipTypeCount(RelationshipType.Inherits, TotalNeighbors: 1, MissingNeighbors: 1)
            }));
        });
    }

    [Test]
    public void SummarizeRelationships_OnProperty_AggregatesPropertyAccessorsWithoutInternalLoops()
    {
        var cls = _graph.CreateClass("Cls");
        var prop = _graph.CreateProperty("Count", cls);
        var getter = _graph.CreatePropertyAccessor("get_Count", prop);
        var caller = _graph.CreateMethod("Read", cls);
        var backingField = _graph.CreateField("_count", cls);

        Rel(caller, getter, RelationshipType.Calls);
        Rel(getter, backingField, RelationshipType.Uses);
        Rel(prop, getter, RelationshipType.Uses); // internal property -> accessor link

        var canvas = CanvasWith([prop]);
        var incoming = _explorer.SummarizeIncomingRelationships(canvas, prop.Id);
        var outgoing = _explorer.SummarizeOutgoingRelationships(canvas, prop.Id);

        Assert.Multiple(() =>
        {
            Assert.That(incoming.ByType, Is.EqualTo(new[]
            {
                new RelationshipTypeCount(RelationshipType.Calls, TotalNeighbors: 1, MissingNeighbors: 1)
            }));
            Assert.That(outgoing.ByType, Is.EqualTo(new[]
            {
                new RelationshipTypeCount(RelationshipType.Uses, TotalNeighbors: 1, MissingNeighbors: 1)
            }));
        });
    }

    [Test]
    public void SummarizeIncomingRelationships_RespectsVisibilityPredicates()
    {
        var target = _graph.CreateClass("Target");
        var cls = _graph.CreateClass("Owner");
        var creator = _graph.CreateMethod("Make", cls);
        var field = _graph.CreateField("_target", cls);
        var methodUser = _graph.CreateMethod("Use", cls);

        Rel(creator, target, RelationshipType.Creates);
        Rel(field, target, RelationshipType.Uses);
        Rel(methodUser, target, RelationshipType.Uses);

        var canvas = CanvasWith([target]);
        var summary = _explorer.SummarizeIncomingRelationships(
            canvas,
            target.Id,
            isElementVisible: e => e.ElementType != CodeElementType.Field,
            isRelationshipVisible: r => r.Type != RelationshipType.Uses);

        Assert.Multiple(() =>
        {
            Assert.That(summary.TotalNeighbors, Is.EqualTo(1));
            Assert.That(summary.MissingNeighbors, Is.EqualTo(1));
            Assert.That(summary.ByType, Is.EqualTo(new[]
            {
                new RelationshipTypeCount(RelationshipType.Creates, TotalNeighbors: 1, MissingNeighbors: 1)
            }));
        });
    }
}