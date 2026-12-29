using CodeParserTests.Helper;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.DsmMatrix.Model;

namespace CodeParserTests.UnitTests.DsmMatrix;

[TestFixture]
public class CodeGraphDsmBuilderTests
{
    [SetUp]
    public void SetUp()
    {
        _graph = new TestCodeGraph();
    }

    private TestCodeGraph _graph = null!;

    private static void Rel(CodeElement source, CodeElement target, RelationshipType type = RelationshipType.Uses)
    {
        source.Relationships.Add(new Relationship(source.Id, target.Id, type));
    }

    private DsmModel Build()
    {
        return CodeGraphDsmBuilder.Build(_graph);
    }

    private static List<DsmElement> AllElements(DsmModel model)
    {
        var result = new List<DsmElement>();
        Collect(model.Root);
        return result;

        void Collect(DsmElement element)
        {
            foreach (var child in element.Children)
            {
                result.Add(child);
                Collect(child);
            }
        }
    }

    private static DsmElement Find(DsmModel model, string fullName)
    {
        return AllElements(model).Single(e => e.FullName == fullName);
    }

    private static IEnumerable<string> ChildNames(DsmElement element)
    {
        return element.Children.Select(e => e.Name);
    }

    [Test]
    public void EmptyGraph_AddsNothing()
    {
        Assert.That(AllElements(Build()), Is.Empty);
    }

    [Test]
    public void TypeUnderNamespace_RecreatesHierarchyFromParentChain()
    {
        var assembly = _graph.CreateAssembly("Asm");
        var ns = _graph.CreateNamespace("Ns", assembly);
        _graph.CreateClass("A", ns);

        var element = Find(Build(), "Asm.Ns.A");

        Assert.Multiple(() =>
        {
            Assert.That(element.TypeName, Is.EqualTo(nameof(CodeElementType.Class)));
            Assert.That(element.CodeElementId, Is.EqualTo("A"));
            Assert.That(element.Level, Is.EqualTo(3));
        });
    }

    [Test]
    public void TypeNameContainsDots_StaysASingleElement()
    {
        var assembly = _graph.CreateAssembly("Asm");
        _graph.CreateClass("Weird.Name", assembly);

        Assert.That(AllElements(Build()), Has.Count.EqualTo(2), "assembly plus one type, no split");
    }

    [Test]
    public void MethodCallsBetweenTypes_AreLiftedToOneDependency()
    {
        var a = _graph.CreateClass("A");
        var m1 = _graph.CreateMethod("A.M1", a);
        var m2 = _graph.CreateMethod("A.M2", a);
        _graph.CreateField("A.F", a);
        var b = _graph.CreateClass("B");
        var bm = _graph.CreateMethod("B.M", b);
        Rel(m1, bm, RelationshipType.Calls);
        Rel(m2, bm, RelationshipType.Calls);

        var model = Build();

        Assert.Multiple(() =>
        {
            Assert.That(AllElements(model), Has.Count.EqualTo(2), "only the types");
            Assert.That(model.GetWeight(Find(model, "A"), Find(model, "B")), Is.EqualTo(1), "two calls, one edge");
            Assert.That(model.GetWeight(Find(model, "B"), Find(model, "A")), Is.Zero);
        });
    }

    [Test]
    public void ExternalType_IsExcluded()
    {
        var a = _graph.CreateClass("A");
        Rel(a, _graph.CreateExternalClass("Ext"));

        Assert.That(ChildNames(Build().Root), Is.EqualTo(new[] { "A" }));
    }

    [Test]
    public void Weights_AreSummedUpForContainers()
    {
        var asm1 = _graph.CreateAssembly("Asm1");
        var a = _graph.CreateClass("A", asm1);
        var b = _graph.CreateClass("B", asm1);
        var asm2 = _graph.CreateAssembly("Asm2");
        var x = _graph.CreateClass("X", asm2);
        var y = _graph.CreateClass("Y", asm2);
        Rel(a, x);
        Rel(a, y);
        Rel(b, x);
        Rel(a, b);

        var model = Build();
        var first = Find(model, "Asm1");
        var second = Find(model, "Asm2");

        Assert.Multiple(() =>
        {
            Assert.That(model.GetWeight(first, second), Is.EqualTo(3), "the dependency inside Asm1 does not count");
            Assert.That(model.GetWeight(first, Find(model, "Asm2.X")), Is.EqualTo(2));
            Assert.That(model.GetWeight(Find(model, "Asm1.A"), second), Is.EqualTo(2));
            Assert.That(model.GetWeight(second, first), Is.Zero);
            Assert.That(model.GetWeight(Find(model, "Asm1.A"), first), Is.Zero, "never towards the own container");
            Assert.That(model.GetProviders(model.Root), Is.Empty);
        });
    }

    [Test]
    public void DependencyOnNestedType_CountsNowhere()
    {
        var outer = _graph.CreateClass("Outer");
        var inner = _graph.CreateClass("Inner", outer);
        Rel(outer, inner);
        Rel(inner, outer);

        var model = Build();

        Assert.Multiple(() =>
        {
            Assert.That(model.GetProviders(Find(model, "Outer")), Is.Empty);
            Assert.That(model.GetProviders(Find(model, "Outer.Inner")), Is.Empty);
        });
    }

    [Test]
    public void AcyclicChain_IsSortedSoThatDependenciesSitBelowTheDiagonal()
    {
        // A -> B -> C, added in an order that is not the dependency order.
        var b = _graph.CreateClass("B");
        var c = _graph.CreateClass("C");
        var a = _graph.CreateClass("A");
        Rel(a, b);
        Rel(b, c);

        Assert.That(ChildNames(Build().Root), Is.EqualTo(new[] { "A", "B", "C" }));
    }

    [Test]
    public void Order_NumbersTheFullyExpandedTree()
    {
        var asm1 = _graph.CreateAssembly("Asm1");
        var asm2 = _graph.CreateAssembly("Asm2");
        var a = _graph.CreateClass("A", asm1);
        var b = _graph.CreateClass("B", asm2);
        Rel(a, b);

        var orders = AllElements(Build()).Select(e => (e.FullName, e.Order));

        Assert.That(orders, Is.EqualTo(new[] { ("Asm1", 1), ("Asm1.A", 2), ("Asm2", 3), ("Asm2.B", 4) }));
    }

    [Test]
    public void ChainOfPassThroughNamespaces_IsMergedIntoOneElement()
    {
        // A -> B -> C where only C branches: one level named after all three.
        var assembly = _graph.CreateAssembly("Asm");
        var a = _graph.CreateNamespace("A", assembly);
        var b = _graph.CreateNamespace("B", a);
        var c = _graph.CreateNamespace("C", b);
        _graph.CreateClass("X", c);
        _graph.CreateClass("Y", c);

        var model = Build();

        Assert.Multiple(() =>
        {
            Assert.That(ChildNames(Find(model, "Asm")), Is.EqualTo(new[] { "A.B.C" }));
            Assert.That(ChildNames(Find(model, "Asm.A.B.C")), Is.EquivalentTo(new[] { "X", "Y" }));
        });
    }

    [Test]
    public void NamespaceThatBranches_EndsTheMerge()
    {
        // The usual shape: the root namespace repeats the name of the assembly.
        var assembly = _graph.CreateAssembly("CSharpCodeAnalyst.CodeGraph");
        var outer = _graph.CreateNamespace("CSharpCodeAnalyst", assembly);
        var inner = _graph.CreateNamespace("CodeGraph", outer);
        _graph.CreateClass("CodeElement", _graph.CreateNamespace("Graph", inner));
        _graph.CreateClass("TypeGraph", _graph.CreateNamespace("Algorithms", inner));

        var merged = Build().Root.Children.Single().Children.Single();

        Assert.Multiple(() =>
        {
            Assert.That(merged.Name, Is.EqualTo("CSharpCodeAnalyst.CodeGraph"));
            Assert.That(ChildNames(merged), Is.EquivalentTo(new[] { "Graph", "Algorithms" }));
        });
    }

    [Test]
    public void NamespaceWithASingleType_IsKept()
    {
        var assembly = _graph.CreateAssembly("Asm");
        _graph.CreateClass("Only", _graph.CreateNamespace("Ns", assembly));

        Assert.That(ChildNames(Find(Build(), "Asm")), Is.EqualTo(new[] { "Ns" }));
    }

    [Test]
    public void NamespaceThatBranchesIntoAnExternalType_IsKept()
    {
        // Children are counted in the code graph and not in the matrix. The parser does not produce this
        // shape, external elements have a hierarchy of their own. Pinned as the limit of the simple check.
        var assembly = _graph.CreateAssembly("Asm");
        var outer = _graph.CreateNamespace("Outer", assembly);
        var inner = _graph.CreateNamespace("Inner", outer);
        _graph.CreateExternalClass("Ext", outer);
        _graph.CreateClass("A", inner);

        Assert.That(ChildNames(Find(Build(), "Asm")), Is.EqualTo(new[] { "Outer" }));
    }
}
