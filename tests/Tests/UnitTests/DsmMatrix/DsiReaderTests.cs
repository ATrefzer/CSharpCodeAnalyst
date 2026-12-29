using System.IO.Compression;
using System.Text;
using CodeParserTests.Helper;
using CSharpCodeAnalyst.CodeGraph.Export;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.DsmMatrix.Model;

namespace CodeParserTests.UnitTests.DsmMatrix;

[TestFixture]
public class DsiReaderTests
{
    private const string Sample =
        """
        <?xml version="1.0" encoding="utf-8"?>
        <dsimodel elementCount="3" relationCount="3" xmlns="urn:dsi-schema">
          <metadatagroup name="Group"><metadata name="Some" value="Thing" /></metadatagroup>
          <elements>
            <element id="1" name="Lib.Ns.X" type="Class" />
            <element id="2" name="App.A" type="Class" extra="ignored" />
            <element id="3" name="Lib" type="Assembly" />
          </elements>
          <relations>
            <relation from="2" to="1" type="Uses" weight="5" />
            <relation from="2" to="1" type="Calls" weight="2" />
            <relation from="2" to="99" type="Uses" weight="1" />
          </relations>
        </dsimodel>
        """;

    private static DsmModel Read(string xml)
    {
        return DsiReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
    }

    private static void AssertIsSample(DsmModel model)
    {
        var app = model.Root.Children[0];
        var lib = model.Root.Children[1];

        Assert.Multiple(() =>
        {
            Assert.That((app.Name, app.TypeName), Is.EqualTo(("App", "")), "created only as a parent");
            Assert.That((lib.Name, lib.TypeName), Is.EqualTo(("Lib", "Assembly")), "its child came first");
            Assert.That(lib.Children.Single().Children.Single().FullName, Is.EqualTo("Lib.Ns.X"));
            Assert.That(model.GetWeight(app, lib), Is.EqualTo(7), "weights of all relation types add up");
        });
    }

    private static string CreateTempFile()
    {
        return Path.Combine(TestContext.CurrentContext.WorkDirectory, $"dsi-{Guid.NewGuid():N}.dsi");
    }

    [Test]
    public void Read_BuildsTheHierarchyFromTheNames()
    {
        AssertIsSample(Read(Sample));
    }

    [Test]
    public void Read_CompressedFile()
    {
        var path = CreateTempFile();
        try
        {
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using var writer = new StreamWriter(archive.CreateEntry("model.dsi").Open());
                writer.Write(Sample);
            }

            AssertIsSample(DsiReader.Read(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void Read_ReadsOurOwnExport()
    {
        var graph = new TestCodeGraph();
        var a = Add("a", CodeElementType.Class, "A", Add("app", CodeElementType.Assembly, "App", null));
        var x = Add("x", CodeElementType.Class, "X", Add("lib", CodeElementType.Assembly, "Lib", null));
        a.Relationships.Add(new Relationship(a.Id, x.Id, RelationshipType.Uses));

        var path = CreateTempFile();
        try
        {
            DsiExport.Export(path, graph);
            var model = DsiReader.Read(path);

            Assert.Multiple(() =>
            {
                Assert.That(model.Root.Children.Select(e => e.Name), Is.EqualTo(new[] { "App", "Lib" }));
                Assert.That(model.GetWeight(model.Root.Children[0], model.Root.Children[1]), Is.EqualTo(1));
            });
        }
        finally
        {
            File.Delete(path);
        }

        return;

        CodeElement Add(string id, CodeElementType type, string name, CodeElement? parent)
        {
            var element = new CodeElement(id, type, name, parent is null ? name : $"{parent.FullName}.{name}", parent);
            parent?.Children.Add(element);
            graph.Nodes[id] = element;
            return element;
        }
    }

    [TestCase("A.B..ctor", "A|B|.ctor")]
    [TestCase("A.B.", "A|B")]
    [TestCase(".A.B", "A|B")]
    [TestCase("A", "A")]
    public void Read_DotsInTheName_CreateNoNamelessElements(string name, string expected)
    {
        var model = Read($"<dsimodel><elements><element id='1' name='{name}' type='Method' /></elements></dsimodel>");

        var names = new List<string>();
        for (var element = model.Root; element.Children.Count > 0; element = element.Children.Single())
        {
            names.Add(element.Children.Single().Name);
        }

        Assert.That(string.Join("|", names), Is.EqualTo(expected));
    }

    [TestCase("")]
    [TestCase("no xml")]
    [TestCase("<other />")]
    [TestCase("<dsimodel><elements><element name='NoId' /></elements></dsimodel>")]
    [TestCase("<dsimodel><elements>")]
    public void Read_InvalidFile_Throws(string content)
    {
        Assert.That(() => Read(content), Throws.TypeOf<InvalidDataException>());
    }
}
