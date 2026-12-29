using CSharpCodeAnalyst.DsmMatrix.Model;

namespace CodeParserTests.UnitTests.DsmMatrix;

[TestFixture]
public class DsmSearchTests
{
    [SetUp]
    public void SetUp()
    {
        var builder = new DsmModelBuilder();
        _history = builder.AddElement("App.History", "Assembly");
        _dto = builder.AddElement("HistoryDto", "Class", _history);
        _nested = builder.AddElement("Entry", "Struct", _dto);
        _view = builder.AddElement("MainView", "Class", _history, null, true);
        _implied = builder.AddElement("Implied", "", null);
        _model = builder.Build();
    }

    private DsmElement _history = null!;
    private DsmElement _dto = null!;
    private DsmElement _nested = null!;
    private DsmElement _view = null!;
    private DsmElement _implied = null!;
    private DsmModel _model = null!;

    private DsmElement[] Find(string text)
    {
        return DsmSearch.Create(_model, text).Matches.ToArray();
    }

    [Test]
    public void Create_MatchesTheNameAndNotThePath()
    {
        Assert.That(Find("history"), Is.EquivalentTo(new[] { _history, _dto }));
    }

    [Test]
    public void Create_SupportsTheUsualSyntax()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Find("history dto"), Is.EqualTo(new[] { _dto }), "and");
            Assert.That(Find("entry | implied"), Is.EquivalentTo(new[] { _nested, _implied }), "or");
            Assert.That(Find("history -dto"), Is.EqualTo(new[] { _history }), "not");
            Assert.That(Find("HD"), Is.EqualTo(new[] { _dto }), "capitals");
            Assert.That(Find("type:struct"), Is.EqualTo(new[] { _nested }));
            Assert.That(Find("source:generated"), Is.EqualTo(new[] { _view }));
        });
    }

    [TestCase("")]
    [TestCase("  ")]
    [TestCase("|")]
    [TestCase("nothing has this name")]
    public void Create_WithoutAnyMatch(string text)
    {
        Assert.That(Find(text), Is.Empty);
    }

    [Test]
    public void Matches_AreInTheOrderOfTheMatrix()
    {
        var matches = Find("type:class | type:struct | type:assembly");

        Assert.That(matches, Is.EqualTo(new[] { _history, _dto, _nested, _view }.OrderBy(e => e.Order)));
        Assert.That(matches[0], Is.EqualTo(_history), "containers first");
    }

    [Test]
    public void CountInside_CountsAllLevelsButNotTheElementItself()
    {
        var search = DsmSearch.Create(_model, "history | entry");

        Assert.Multiple(() =>
        {
            Assert.That(search.CountInside(_history), Is.EqualTo(2));
            Assert.That(search.CountInside(_dto), Is.EqualTo(1));
            Assert.That(search.CountInside(_nested), Is.EqualTo(0));
            Assert.That(search.CountInside(_view), Is.EqualTo(0));
        });
    }
}
