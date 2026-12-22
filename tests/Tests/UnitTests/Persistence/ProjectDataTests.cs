using CodeParserTests.Helper;
using CSharpCodeAnalyst.CodeGraph.Declarations;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Persistence;
using CSharpCodeAnalyst.Persistence.Dto;
using CSharpCodeAnalyst.Persistence.Json;
using CSharpCodeAnalyst.Resources;

namespace CodeParserTests.UnitTests.Persistence;

[TestFixture]
public class ProjectDataTests
{
    private static CodeGraph RoundTrip(CodeGraph graph)
    {
        var projectData = new ProjectData();
        projectData.SetCodeGraph(graph);
        return projectData.GetCodeGraph();
    }

    [Test]
    public void RoundTrip_KeepsIsExternal()
    {
        // IsExternal was not part of the persisted element, so a saved and reloaded project came back with
        // the whole framework counted as the solution's own code: it fed the type graph behind the system
        // metrics, the architectural rules, and showed up as extra rows in the DSM matrix.
        var graph = new TestCodeGraph();
        var assembly = graph.CreateAssembly("Asm");
        var ns = graph.CreateNamespace("Ns", assembly);
        graph.CreateClass("Internal", ns);
        graph.CreateExternalClass("External", ns);

        var restored = RoundTrip(graph);

        Assert.Multiple(() =>
        {
            Assert.That(restored.Nodes["Internal"].IsExternal, Is.False);
            Assert.That(restored.Nodes["External"].IsExternal, Is.True);
        });
    }

    [Test]
    public void RoundTrip_KeepsTheHierarchyAndTheRelationships()
    {
        var graph = new TestCodeGraph();
        var assembly = graph.CreateAssembly("Asm");
        var ns = graph.CreateNamespace("Ns", assembly);
        var a = graph.CreateClass("A", ns);
        var b = graph.CreateClass("B", ns);
        a.Relationships.Add(new Relationship(a.Id, b.Id, RelationshipType.Uses));

        var restored = RoundTrip(graph);

        Assert.Multiple(() =>
        {
            Assert.That(restored.Nodes.Count, Is.EqualTo(4));
            Assert.That(restored.Nodes["A"].Parent!.Id, Is.EqualTo("Ns"));
            Assert.That(restored.Nodes["Ns"].Parent!.Id, Is.EqualTo("Asm"));
            Assert.That(restored.Nodes["A"].Relationships.Single().TargetId, Is.EqualTo("B"));
        });
    }

    [Test]
    public async Task ProjectFile_KeepsWhatTheParserRecordedBesideTheGraph()
    {
        // Through the real storage: it reads with other serializer options than it writes.
        var store = new ExternalContractStore();
        store.Add("C.Dispose", "IDisposable.Dispose");
        store.AddInheritedImplementation("Base.Run", "IRun.Run", "Derived");
        var projectData = new ProjectData();
        projectData.SetExternalContracts(store);

        var file = Path.GetTempFileName();
        try
        {
            var storage = new JsonProjectStorage();
            Assert.That(storage.SaveToFile(projectData, file).IsSuccess, Is.True);
            var loaded = await storage.LoadFromFileAsync(file);

            Assert.Multiple(() =>
            {
                Assert.That(loaded.Data!.GetExternalContracts(), Is.EqualTo(store.Contracts));
                Assert.That(loaded.Data!.GetInheritedImplementations(),
                    Is.EqualTo(new[] { new InheritedImplementation("Base.Run", "IRun.Run", "Derived") }));
            });
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    public void ProjectFile_StartsWithTheCurrentFormatVersion()
    {
        var file = Path.GetTempFileName();
        try
        {
            new JsonProjectStorage().SaveToFile(new ProjectData(), file);

            Assert.That(File.ReadAllText(file), Does.StartWith($"{{\"FormatVersion\":{ProjectFormat.Current},"));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    public async Task ProjectFile_OfANewerFormat_IsRejectedBeforeTheContentIsRead()
    {
        // CodeElements is no list here. Reading the content first would end in a JSON error.
        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, """{ "CodeElements": { "Other": 1 }, "FormatVersion": 9999 }""");
            var loaded = await new JsonProjectStorage().LoadFromFileAsync(file);

            Assert.That(loaded.IsSuccess, Is.False);
            Assert.That(loaded.Error!.Message, Is.EqualTo(string.Format(Strings.ProjectFormat_TooNew_Message, 9999, ProjectFormat.Current)));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [TestCase(1, false)]
    [TestCase(2, true)]
    [TestCase(3, true)]
    [TestCase(4, false)]
    public void ProjectFormat_AcceptsOnlyTheSupportedRange(int version, bool isReadable)
    {
        // The day old files are dropped: this application reads 2 to 3.
        Action check = () => ProjectFormat.EnsureReadable(version, 2, 3);

        Assert.That(check, isReadable ? Throws.Nothing : Throws.InstanceOf<InvalidDataException>());
    }

    [Test]
    public async Task ProjectFile_WithoutAFormatVersion_StillLoads()
    {
        // Saved before the version existed. NotifyingTypes was dropped, InheritedImplementations came later.
        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, """{ "NotifyingTypes": ["ViewModel"] }""");
            var loaded = await new JsonProjectStorage().LoadFromFileAsync(file);

            Assert.That(loaded.IsSuccess, Is.True);
            Assert.That(loaded.Data!.GetInheritedImplementations(), Is.Empty);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    public async Task ProjectFile_WithAnIncompleteInheritedImplementation_DropsIt()
    {
        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file,
                """{"FormatVersion":1,"InheritedImplementations":[{"MemberId":"Base.Run","ContractMemberId":"IRun.Run"}]}""");
            var loaded = await new JsonProjectStorage().LoadFromFileAsync(file);

            Assert.That(loaded.Data!.GetInheritedImplementations(), Is.Empty);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    public async Task ProjectFile_WithUtf8Bom_LoadsFormatVersionAndContent()
    {
        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, """{"FormatVersion":1,"CodeElements":[]}""", new System.Text.UTF8Encoding(true));
            var loaded = await new JsonProjectStorage().LoadFromFileAsync(file);

            Assert.That(loaded.IsSuccess, Is.True);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    public async Task ProjectFile_OfANewerFormatFirst_StopsAtHeaderWithoutReadingRest()
    {
        // Trailing bytes after FormatVersion are not even valid JSON: proves the header check stops immediately.
        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, """{"FormatVersion":9999,"CodeElements":not-json""");
            var loaded = await new JsonProjectStorage().LoadFromFileAsync(file);

            Assert.That(loaded.IsSuccess, Is.False);
            Assert.That(loaded.Error!.Message, Is.EqualTo(string.Format(Strings.ProjectFormat_TooNew_Message, 9999, ProjectFormat.Current)));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
