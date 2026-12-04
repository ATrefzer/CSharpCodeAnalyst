using System.IO;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Features.CodePreview;
using CSharpCodeAnalyst.Shared;
using CSharpCodeAnalyst.Shared.Services;

namespace CodeParserTests.UnitTests.CodePreview;

[TestFixture]
public class CodePreviewTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"csca-preview-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private string WriteTempFile(string name, params string[] lines)
    {
        var path = Path.Combine(_tempDir, name);
        File.WriteAllLines(path, lines);
        return path;
    }

    [Test]
    public void SnippetReader_ReadsFullFileHighlightsTargetAndExpandsTabs()
    {
        var file = WriteTempFile("Sample.cs",
            "namespace Demo;",
            "public class Foo",
            "{",
            "\tpublic void Run() { }",
            "}");

        var reader = new SourceCodeSnippetReader();
        var result = reader.Read(new SourceLocation(file, 4, 1));

        Assert.Multiple(() =>
        {
            Assert.That(result.ErrorMessage, Is.Null);
            Assert.That(result.NoticeMessage, Is.Null);
            Assert.That(result.Lines.Count, Is.EqualTo(5));
            Assert.That(result.TargetLineIndex, Is.EqualTo(3));
            Assert.That(result.Lines[3].LineNumber, Is.EqualTo(4));
            Assert.That(result.Lines[3].IsTarget, Is.True);
            Assert.That(result.Lines[3].Text, Is.EqualTo("    public void Run() { }"));
            Assert.That(result.Lines.Count(l => l.IsTarget), Is.EqualTo(1));
        });
    }

    [Test]
    public void SnippetReader_ClampsTargetLinePastEndOfFile()
    {
        var file = WriteTempFile("Short.cs", "line1", "line2");

        var reader = new SourceCodeSnippetReader();
        var result = reader.Read(new SourceLocation(file, 99, 1));

        Assert.Multiple(() =>
        {
            Assert.That(result.ErrorMessage, Is.Null);
            Assert.That(result.TargetLineIndex, Is.EqualTo(1));
            Assert.That(result.Lines[1].IsTarget, Is.True);
        });
    }

    [Test]
    public void SnippetReader_MissingFileReturnsFriendlyError()
    {
        var missingPath = Path.Combine(_tempDir, "DoesNotExist.cs");
        var reader = new SourceCodeSnippetReader();

        var result = reader.Read(new SourceLocation(missingPath, 10, 1));

        Assert.Multiple(() =>
        {
            Assert.That(result.Lines, Is.Empty);
            Assert.That(result.TargetLineIndex, Is.EqualTo(-1));
            Assert.That(result.ErrorMessage, Does.Contain("DoesNotExist.cs"));
        });
    }

    [Test]
    public void SnippetReader_LargeFileFallsBackToBoundedWindowWithNotice()
    {
        var allLines = Enumerable.Range(1, 200).Select(i => $"// line {i}").ToArray();
        var file = WriteTempFile("Large.cs", allLines);

        // Configure low line threshold so window fallback triggers deterministically.
        var reader = new SourceCodeSnippetReader(maxFullFileLines: 50, windowBefore: 5, windowAfter: 10);
        var result = reader.Read(new SourceLocation(file, 100, 1));

        Assert.Multiple(() =>
        {
            Assert.That(result.ErrorMessage, Is.Null);
            Assert.That(result.NoticeMessage, Is.Not.Null.And.Not.Empty);
            Assert.That(result.Lines.First().LineNumber, Is.EqualTo(95));
            Assert.That(result.Lines.Last().LineNumber, Is.EqualTo(110));
            Assert.That(result.TargetLineIndex, Is.EqualTo(5));
            Assert.That(result.Lines[result.TargetLineIndex].LineNumber, Is.EqualTo(100));
            Assert.That(result.Lines[result.TargetLineIndex].IsTarget, Is.True);
        });
    }

    [Test]
    public void PreviewViewModel_DeduplicatesLocationsAndNavigatesPreviousAndNext()
    {
        var fileA = WriteTempFile("A.cs", "a1", "a2", "a3");
        var fileB = WriteTempFile("B.cs", "b1", "b2", "b3");

        SourceLocation? openedInEditor = null;
        var scrolledIndices = new List<int>();
        var vm = new CodePreviewViewModel(new SourceCodeSnippetReader(), loc => openedInEditor = loc);
        vm.ScrollToLineRequested += idx => scrolledIndices.Add(idx);

        var loc1 = new SourceLocation(fileA, 2, 1);
        var loc1Dup = new SourceLocation(fileA, 2, 1);
        var loc2 = new SourceLocation(fileB, 3, 1);

        // Initial index points at loc2 (index 2 before deduplication -> index 1 after).
        vm.ShowLocations("Class: Partial", [loc1, loc1Dup, loc2], initialIndex: 2);

        Assert.Multiple(() =>
        {
            Assert.That(vm.Title, Is.EqualTo("Class: Partial"));
            Assert.That(vm.HasMultipleLocations, Is.True);
            Assert.That(vm.LocationCounterText, Is.EqualTo("2 / 2"));
            Assert.That(vm.FileHeader, Is.EqualTo("B.cs:3"));
            Assert.That(vm.PreviousLocationCommand.CanExecute(null), Is.True);
            Assert.That(vm.NextLocationCommand.CanExecute(null), Is.False);
            Assert.That(scrolledIndices.Last(), Is.EqualTo(2));
        });

        vm.PreviousLocationCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(vm.LocationCounterText, Is.EqualTo("1 / 2"));
            Assert.That(vm.FileHeader, Is.EqualTo("A.cs:2"));
            Assert.That(vm.PreviousLocationCommand.CanExecute(null), Is.False);
            Assert.That(vm.NextLocationCommand.CanExecute(null), Is.True);
        });

        vm.OpenInEditorCommand.Execute(null);
        Assert.That(openedInEditor, Is.EqualTo(loc1));
    }

    [Test]
    public void PreviewViewModel_ShowNoLocation_ClearsCodeAndDisablesEditorCommand()
    {
        var vm = new CodePreviewViewModel(new SourceCodeSnippetReader(), _ => { });
        vm.ShowNoLocation("Namespace: Demo");

        Assert.Multiple(() =>
        {
            Assert.That(vm.Title, Is.EqualTo("Namespace: Demo"));
            Assert.That(vm.HasCode, Is.False);
            Assert.That(vm.HasError, Is.True);
            Assert.That(vm.OpenInEditorCommand.CanExecute(null), Is.False);
        });
    }

    [Test]
    public void CanPreview_AllowsMultiLocationElementsAndBundledEdges()
    {
        var partialClass = new CodeElement("c1", CodeElementType.Class, "MyPartial", "Ns.MyPartial", null);
        partialClass.SourceLocations.Add(new SourceLocation("a.cs", 1, 1));
        partialClass.SourceLocations.Add(new SourceLocation("b.cs", 1, 1));

        var ns = new CodeElement("ns1", CodeElementType.Namespace, "Ns", "Ns", null);
        ns.SourceLocations.Add(new SourceLocation("a.cs", 1, 1));

        var rel1 = new Relationship("a", "b", RelationshipType.Calls);
        rel1.SourceLocations.Add(new SourceLocation("a.cs", 10, 1));
        var rel2 = new Relationship("a", "b", RelationshipType.Calls);
        rel2.SourceLocations.Add(new SourceLocation("a.cs", 20, 1));

        Assert.Multiple(() =>
        {
            Assert.That(SourceLocationNavigator.CanJump(partialClass), Is.False);
            Assert.That(SourceLocationNavigator.CanPreview(partialClass), Is.True);
            Assert.That(SourceLocationNavigator.CanPreview(ns), Is.False);
            Assert.That(SourceLocationNavigator.CanJump([rel1, rel2]), Is.False);
            Assert.That(SourceLocationNavigator.CanPreview([rel1, rel2]), Is.True);
        });
    }

    [Test]
    public void ExtractFromQuickInfo_CombinesLocationsAndBuildsReadableTitle()
    {
        var single = new QuickInfo("Method")
        {
            Lines = [new ContextInfoLine { Label = "Name:", Value = "ProcessOrder" }],
            SourceLocations = [new SourceLocation("Order.cs", 12, 1)]
        };

        var (singleTitle, singleLocs) = CodePreviewService.ExtractFromQuickInfo([single]);
        Assert.Multiple(() =>
        {
            Assert.That(singleTitle, Is.EqualTo("Method: ProcessOrder"));
            Assert.That(singleLocs.Count, Is.EqualTo(1));
        });

        var edge1 = new QuickInfo("Relationship: Calls")
        {
            SourceLocations = [new SourceLocation("A.cs", 5, 1)]
        };
        var edge2 = new QuickInfo("Relationship: Uses")
        {
            SourceLocations = [new SourceLocation("A.cs", 8, 1)]
        };

        var (multiTitle, multiLocs) = CodePreviewService.ExtractFromQuickInfo([edge1, edge2]);
        Assert.Multiple(() =>
        {
            Assert.That(multiTitle, Does.Contain("(2)"));
            Assert.That(multiLocs.Count, Is.EqualTo(2));
        });
    }
}
