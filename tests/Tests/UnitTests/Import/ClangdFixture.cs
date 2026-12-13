using System.Reflection;
using CSharpCodeAnalyst.Importers.Clangd;

namespace CodeParserTests.UnitTests.Import;

/// <summary>
///     Converts the recorded clangd-indexer output of TestSuiteClangd (see TestSuiteClangd/README.md).
///     The recording was made in a container where the fixture lived at <see cref="RecordedRoot" />;
///     those file URIs are rewritten to the fixture in this checkout, so the Qt step can read the
///     sources exactly as it would on the machine that ran the indexer.
/// </summary>
internal static class ClangdFixture
{
    private const string RecordedRoot = "file:///work/TestSuiteClangd";

    public static string RecordedIndexPath
    {
        get => Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!, "TestData", "clangd-fixture-index.yaml");
    }

    /// <summary>The fixture sources, relative to the test binary - the same way ApprovalTestBase reaches TestSuite.sln.</summary>
    public static string FixtureDirectory
    {
        get => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!,
            "..", "..", "..", "..", "Fixtures", "TestSuiteClangd"));
    }

    /// <param name="sourceRoot">Source root prefix relative to the fixture ("" for the whole fixture, "src" for src/).</param>
    /// <param name="mode">Hierarchy mode.</param>
    public static (CSharpCodeAnalyst.CodeGraph.Graph.CodeGraph Graph, ClangdYamlConverter Converter) Convert(string sourceRoot,
        ClangdHierarchyMode mode = ClangdHierarchyMode.Declared)
    {
        var fixtureUri = "file:///" + FixtureDirectory.Replace('\\', '/').TrimStart('/');
        var yaml = File.ReadAllText(RecordedIndexPath).Replace(RecordedRoot, fixtureUri, StringComparison.Ordinal);

        var tempFile = Path.Combine(Path.GetTempPath(), "clangd-fixture-" + Guid.NewGuid().ToString("N") + ".yaml");
        File.WriteAllText(tempFile, yaml);
        try
        {
            var root = sourceRoot.Length == 0 ? FixtureDirectory : Path.Combine(FixtureDirectory, sourceRoot);
            var converter = new ClangdYamlConverter(mode, root);
            return (converter.Convert(tempFile, "Fixture"), converter);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }
}
