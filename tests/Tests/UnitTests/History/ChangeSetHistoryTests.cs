using CSharpCodeAnalyst.History.Model;

namespace CodeParserTests.UnitTests.History;

[TestFixture]
public class ChangeSetHistoryTests
{
    private string _file = "";

    [SetUp]
    public void SetUp()
    {
        // GetArtifactSummary only keeps files that exist on disk.
        _file = Path.GetTempFileName();
    }

    [TearDown]
    public void TearDown()
    {
        File.Delete(_file);
    }

    [Test]
    public void ArtifactDate_IsTheNewestCommit_WhenTheFirstSeenIsOlder()
    {
        // Newest first means children before parents. Parallel branches come block by block,
        // so an older commit can be seen before a newer one (nunit: a commit and its rebased copy).
        var history = new ChangeSetHistory([
            CreateChangeSet("original", new DateTime(2026, 3, 18)),
            CreateChangeSet("rebased copy", new DateTime(2026, 3, 26))
        ]);

        var artifact = history.GetArtifactSummary(new Filter()).Single();

        Assert.That(artifact.Date, Is.EqualTo(new DateTime(2026, 3, 26)));
    }

    private ChangeSet CreateChangeSet(string hash, DateTime date)
    {
        var changeSet = new ChangeSet { Id = hash, Comment = hash, Committer = "dev", Date = date };
        changeSet.Items.Add(new ChangeItem
        {
            Id = "file-1",
            Kind = KindOfChange.Edit,
            LocalPath = _file,
            ServerPath = "src/File.cs",
            FromServerPath = "src/File.cs"
        });
        return changeSet;
    }
}
