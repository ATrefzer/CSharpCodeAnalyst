using CSharpCodeAnalyst.CodeGraph.Export;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Importers.Clangd;
using CSharpCodeAnalyst.Linux;

namespace CodeParserTests.UnitTests.Linux;

/// <summary>
///     The Linux command line (<c>CSharpCodeAnalyst.Linux -clangd</c>). Verifies option validation,
///     multi-YAML merging, and round-tripping through the plain text graph format.
/// </summary>
[TestFixture]
public class LinuxClangdCommandTests
{
    private string _root = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "LinuxClangdCommandTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private string WriteYaml(string fileName, string content)
    {
        var path = Path.Combine(_root, fileName);
        File.WriteAllText(path, content);
        return path;
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunAsync(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exitCode = await CommandLine.RunAsync(args, output, error, CancellationToken.None);
        return (exitCode, output.ToString(), error.ToString());
    }

    [Test]
    public async Task BothCommandsGiven_Fails()
    {
        var (exitCode, _, error) = await RunAsync("-doxygen", "-clangd", "-out:graph.txt");

        Assert.That(exitCode, Is.EqualTo(CommandLine.Failure));
        Assert.That(error, Does.Contain("not both"));
    }

    [Test]
    public async Task MissingYamlArgument_Fails()
    {
        var (exitCode, _, error) = await RunAsync("-clangd", $"-out:{Path.Combine(_root, "graph.txt")}");

        Assert.That(exitCode, Is.EqualTo(CommandLine.Failure));
        Assert.That(error, Does.Contain("-yaml:"));
    }

    [Test]
    public async Task DirectoriesWithoutSourceRoot_Fails()
    {
        var yaml = WriteYaml("index.yaml", string.Empty);

        var (exitCode, _, error) = await RunAsync("-clangd", $"-yaml:{yaml}", $"-out:{Path.Combine(_root, "graph.txt")}",
            "-hierarchy:directories");

        Assert.That(exitCode, Is.EqualTo(CommandLine.Failure));
        Assert.That(error, Does.Contain("-source:"));
    }

    [Test]
    public async Task ExportsPlainTextGraph_ThatRoundTripsCleanly()
    {
        var yaml = WriteYaml("index.yaml", """
                                           --- !Symbol
                                           ID:              A
                                           Name:            Base
                                           Scope:           'demo::'
                                           SymInfo:
                                             Kind:            Class
                                             Lang:            Cpp
                                           CanonicalDeclaration:
                                             FileURI:         'file:///repo/src/base.h'
                                             Start:
                                               Line:            2
                                               Column:          6
                                           ...
                                           --- !Symbol
                                           ID:              B
                                           Name:            Derived
                                           Scope:           'demo::'
                                           SymInfo:
                                             Kind:            Class
                                             Lang:            Cpp
                                           CanonicalDeclaration:
                                             FileURI:         'file:///repo/src/derived.h'
                                             Start:
                                               Line:            4
                                               Column:          6
                                           ...
                                           --- !Symbol
                                           ID:              B_CTOR
                                           Name:            Derived
                                           Scope:           'demo::Derived::'
                                           SymInfo:
                                             Kind:            Constructor
                                             Lang:            Cpp
                                           CanonicalDeclaration:
                                             FileURI:         'file:///repo/src/derived.h'
                                             Start:
                                               Line:            6
                                               Column:          4
                                           ...
                                           --- !Symbol
                                           ID:              FN
                                           Name:            Build
                                           Scope:           'demo::'
                                           SymInfo:
                                             Kind:            Function
                                             Lang:            Cpp
                                           CanonicalDeclaration:
                                             FileURI:         'file:///repo/src/main.cpp'
                                             Start:
                                               Line:            10
                                               Column:          0
                                           ...
                                           --- !Relations
                                           Subject:
                                             ID:              A
                                           Predicate:       0
                                           Object:
                                             ID:              B
                                           ...
                                           --- !Refs
                                           ID:              B_CTOR
                                           References:
                                             - Kind:            28
                                               Location:
                                                 FileURI:         'file:///repo/src/main.cpp'
                                                 Start:
                                                   Line:            12
                                                   Column:          10
                                               Container:
                                                 ID:              FN
                                           ...
                                           """);

        var outputFile = Path.Combine(_root, "out", "graph.txt");

        var (exitCode, output, error) = await RunAsync(
            "-clangd",
            $"-yaml:{yaml}",
            "-source:/repo/src",
            $"-out:{outputFile}",
            "-name:My Project");

        Assert.That(exitCode, Is.EqualTo(CommandLine.Success), error);
        Assert.That(output, Does.Contain("Using 'MyProject'"));
        Assert.That(File.Exists(outputFile), Is.True);

        var reloaded = CodeGraphSerializer.DeserializeFromFile(outputFile);

        var derived = reloaded.Nodes.Values.Single(n => n.Name == "Derived" && n.ElementType == CodeElementType.Class);
        var baseClass = reloaded.Nodes.Values.Single(n => n.Name == "Base" && n.ElementType == CodeElementType.Class);
        var buildFn = reloaded.Nodes.Values.Single(n => n.Name == "Build");
        var ctor = reloaded.Nodes.Values.Single(n => n.Name == "Derived" && n.ElementType == CodeElementType.Method);

        Assert.That(derived.FullName, Is.EqualTo("MyProject.demo.Derived"));
        Assert.That(ctor.MemberRole, Is.EqualTo(MemberRole.Constructor));
        Assert.That(derived.Relationships.Any(r => r.TargetId == baseClass.Id && r.Type == RelationshipType.Inherits), Is.True);
        Assert.That(buildFn.Relationships.Any(r => r.TargetId == derived.Id && r.Type == RelationshipType.Creates), Is.True);
        Assert.That(buildFn.Relationships.Any(r => r.TargetId == ctor.Id && r.Type == RelationshipType.Calls), Is.True);
    }

    [Test]
    public async Task RepeatableYamlArguments_MergeMultipleFiles()
    {
        var yaml1 = WriteYaml("one.yaml", """
                                          --- !Symbol
                                          ID:              S1
                                          Name:            Alpha
                                          Scope:           'pkg::'
                                          SymInfo:
                                            Kind:            Class
                                            Lang:            Cpp
                                          CanonicalDeclaration:
                                            FileURI:         'file:///repo/src/a.h'
                                          ...
                                          """);
        var yaml2 = WriteYaml("two.yaml", """
                                          --- !Symbol
                                          ID:              S2
                                          Name:            Beta
                                          Scope:           'pkg::'
                                          SymInfo:
                                            Kind:            Class
                                            Lang:            Cpp
                                          CanonicalDeclaration:
                                            FileURI:         'file:///repo/src/b.h'
                                          ...
                                          """);
        var outputFile = Path.Combine(_root, "merged.txt");

        var (exitCode, _, error) = await RunAsync(
            "-clangd",
            $"-yaml:{yaml1}",
            $"-yaml:{yaml2}",
            "-source:/repo/src",
            $"-out:{outputFile}");

        Assert.That(exitCode, Is.EqualTo(CommandLine.Success), error);

        var reloaded = CodeGraphSerializer.DeserializeFromFile(outputFile);
        Assert.That(reloaded.Nodes.Values.Any(n => n.Name == "Alpha"), Is.True);
        Assert.That(reloaded.Nodes.Values.Any(n => n.Name == "Beta"), Is.True);
    }
}
