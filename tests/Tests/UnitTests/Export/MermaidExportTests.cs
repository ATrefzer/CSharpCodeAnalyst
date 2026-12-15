using CodeParserTests.Helper;
using CSharpCodeAnalyst.CodeGraph.Export;
using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CodeParserTests.UnitTests.Export;

[TestFixture]
public class MermaidExportTests
{
    private static string Export(CodeGraph g)
    {
        var exporter = new MermaidExport();
        return exporter.Export(g);
    }

    private static TestCodeGraph BuildBasicGraph()
    {
        var g = new TestCodeGraph();

        // Assembly & namespace conflict scenario
        var asm = g.CreateAssembly("MyAsm");
        var nsExport = g.CreateNamespace("Export", asm);

        // Types
        var iface = g.CreateInterface("Export-IService", nsExport);
        var baseClass = g.CreateClass("Export-Base", nsExport);

        // Dots should be replaced in identifier (aka FullName)
        var implClass = g.CreateClass("Export-ServiceImpl", nsExport, "Export.ServiceImpl");

        var structType = g.CreateStruct("Export-Data", nsExport);
        var enumType = g.CreateEnum("Export-Color", nsExport);
        var recordType = g.CreateRecord("Export-RecordA", nsExport);
        var delegateType = g.CreateDelegate("Export-StringHandler", nsExport);
        g.CreateClass("Export-Export", nsExport); // name same as namespace

        // Members in impl class (order check)
        var methodA = g.CreateMethod("Export-ServiceImpl.DoWork", implClass);
        g.CreateProperty("Export-ServiceImpl.State", implClass);
        g.CreateEvent("Export-ServiceImpl.Changed", implClass);
        var fieldRef = g.CreateField("Export-ServiceImpl._data", implClass);

        // Relationships
        implClass.Relationships.Add(new Relationship(implClass.Id, iface.Id, RelationshipType.Implements));
        implClass.Relationships.Add(new Relationship(implClass.Id, baseClass.Id, RelationshipType.Inherits));
        // Field association (_data -> Export.Data)
        fieldRef.Relationships.Add(new Relationship(fieldRef.Id, structType.Id, RelationshipType.Uses));
        // Additional weak dependency from method to enum
        methodA.Relationships.Add(new Relationship(methodA.Id, enumType.Id, RelationshipType.Uses));
        // Record creation
        methodA.Relationships.Add(new Relationship(methodA.Id, recordType.Id, RelationshipType.Creates));
        // Delegate usage
        methodA.Relationships.Add(new Relationship(methodA.Id, delegateType.Id, RelationshipType.Uses));
        // Self method call (should not create self weak dependency arrow)
        methodA.Relationships.Add(new Relationship(methodA.Id, methodA.Id, RelationshipType.Calls));

        return g;
    }

    [Test]
    public void Export_ShouldContainRawClassDiagramHeader()
    {
        var text = Export(BuildBasicGraph());
        Assert.Multiple(() =>
        {
            Assert.That(text, Does.StartWith("classDiagram"));
            Assert.That(text, Does.Not.Contain("@startuml"));
            Assert.That(text, Does.Not.Contain("@enduml"));
            Assert.That(text, Does.Not.Contain("```"));
        });
    }

    [Test]
    public void TypeIdentifier_ShouldReplaceDotsWithUnderscores_AndKeepLabel()
    {
        var text = Export(BuildBasicGraph());
        Assert.That(text, Contains.Substring("class Export_ServiceImpl[\"Export-ServiceImpl\"] {"));
    }

    [Test]
    public void NestedNamespaces_ShouldBeEmittedHierarchically()
    {
        var text = Export(BuildBasicGraph());
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var asmIndex = lines.IndexOf("namespace MyAsm {");
        var nsIndex = lines.IndexOf("    namespace Export {");

        Assert.Multiple(() =>
        {
            Assert.That(asmIndex, Is.GreaterThan(-1));
            Assert.That(nsIndex, Is.GreaterThan(asmIndex));
        });
    }

    [Test]
    public void NamespaceAndClassSameName_ShouldUseAliasForClass()
    {
        var text = Export(BuildBasicGraph());
        Assert.Multiple(() =>
        {
            Assert.That(text, Contains.Substring("namespace Export {"));
            Assert.That(text, Contains.Substring("class Export_Export[\"Export-Export\"]"));
        });
    }

    [Test]
    public void Members_ShouldBeOrderedAndFormatted()
    {
        var text = Export(BuildBasicGraph());
        var lines = text.Split('\n');
        var startIndex = Array.FindIndex(lines, l => l.Contains("class Export_ServiceImpl[\"Export-ServiceImpl\"] {"));
        Assert.That(startIndex, Is.GreaterThan(-1));
        var endIndex = Array.FindIndex(lines, startIndex + 1, l => l.Trim() == "}");
        Assert.That(endIndex, Is.GreaterThan(startIndex));
        var memberLines = lines.Skip(startIndex + 1).Take(endIndex - startIndex - 1).Select(l => l.Trim()).ToList();

        // Expect order: Method (), Property, Event, Field
        var expectedOrder = new[]
        {
            "Export-ServiceImpl.DoWork()",
            "Export-ServiceImpl.State",
            "Export-ServiceImpl.Changed",
            "Export-ServiceImpl._data"
        };
        Assert.That(memberLines, Is.EqualTo(expectedOrder));
    }

    [Test]
    public void Stereotypes_ShouldBeRenderedInsideClassBlocks()
    {
        var text = Export(BuildBasicGraph());
        Assert.Multiple(() =>
        {
            AssertBlockContains(text, "class Export_IService[\"Export-IService\"] {", "<<interface>>");
            AssertBlockContains(text, "class Export_Data[\"Export-Data\"] {", "<<struct>>");
            AssertBlockContains(text, "class Export_Color[\"Export-Color\"] {", "<<enumeration>>");
            AssertBlockContains(text, "class Export_RecordA[\"Export-RecordA\"] {", "<<record>>");
            AssertBlockContains(text, "class Export_StringHandler[\"Export-StringHandler\"] {", "<<delegate>>");
        });
    }

    [Test]
    public void InheritsAndImplements_ShouldUseCorrectArrows()
    {
        var text = Export(BuildBasicGraph());
        Assert.Multiple(() =>
        {
            Assert.That(text, Contains.Substring("Export_ServiceImpl --|> Export_Base"));
            Assert.That(text, Contains.Substring("Export_ServiceImpl ..|> Export_IService"));
        });
    }

    [Test]
    public void FieldAssociation_ShouldUseDirectedAssociation_NotWeakDependency()
    {
        var text = Export(BuildBasicGraph());
        Assert.Multiple(() =>
        {
            Assert.That(text, Contains.Substring("Export_ServiceImpl --> Export_Data"));
            Assert.That(text, Does.Not.Contain("Export_ServiceImpl ..> Export_Data"));
        });
    }

    [Test]
    public void WeakDependencies_ShouldUseDoubleDotArrow()
    {
        var text = Export(BuildBasicGraph());
        Assert.That(text, Contains.Substring("Export_ServiceImpl ..> Export_Color"));
    }

    [Test]
    public void SelfWeakDependency_ShouldNotBeCreated()
    {
        var text = Export(BuildBasicGraph());
        Assert.That(text, Does.Not.Contain("Export_ServiceImpl ..> Export_ServiceImpl"));
    }

    [Test]
    public void DottedAssemblyName_AndRootTypes_ShouldBePreserved()
    {
        var g = new TestCodeGraph();
        var asm = g.CreateAssembly("Company.Product");
        var ns = g.CreateNamespace("Core", asm);
        g.CreateClass("Widget", ns);
        g.CreateClass("Orphan", null);

        var text = Export(g);

        Assert.Multiple(() =>
        {
            Assert.That(text, Contains.Substring("namespace Company.Product {"));
            Assert.That(text, Contains.Substring("    namespace Core {"));
            Assert.That(text, Contains.Substring("class Orphan[\"Orphan\"]"));
        });
    }

    [Test]
    public void CompilerGeneratedMember_ShouldNotStartWithMermaidVisibilityTilde()
    {
        var g = new TestCodeGraph();
        var cls = g.CreateClass("Program", null);
        g.CreateMethod("<Main>$", cls);

        var text = Export(g);

        Assert.Multiple(() =>
        {
            Assert.That(text, Contains.Substring("_Main~$()"));
            Assert.That(text, Does.Not.Contain("~Main~$()"));
        });
    }

    [Test]
    public void EmptyGraph_ShouldProduceValidMinimalHeader()
    {
        var text = Export(new CodeGraph());
        Assert.That(text.Trim(), Is.EqualTo("classDiagram"));
    }

    private static void AssertBlockContains(string text, string classHeader, string expectedInnerLine)
    {
        var lines = text.Split('\n');
        var startIndex = Array.FindIndex(lines, l => l.Contains(classHeader));
        Assert.That(startIndex, Is.GreaterThan(-1), $"Missing block '{classHeader}'");
        var endIndex = Array.FindIndex(lines, startIndex + 1, l => l.Trim() == "}");
        Assert.That(endIndex, Is.GreaterThan(startIndex), $"Unclosed block '{classHeader}'");
        var innerLines = lines.Skip(startIndex + 1).Take(endIndex - startIndex - 1).Select(l => l.Trim()).ToList();
        Assert.That(innerLines, Does.Contain(expectedInnerLine));
    }
}
