using System.Windows.Threading;
using CodeParserTests.Helper;
using CSharpCodeAnalyst.Features.Graph;

namespace CodeParserTests.UnitTests.Graph;

[TestFixture]
[Apartment(ApartmentState.STA)]
public class GraphSearchViewModelTests
{
    [SetUp]
    public void SetUp()
    {
        _state = new GraphViewState();
        LoadClasses("OrderView", "OrderService");
        _search = new GraphSearchViewModel(_state);
    }

    private GraphViewState _state = null!;
    private GraphSearchViewModel _search = null!;

    [TestCase("order", "2 matches")]
    [TestCase("view", "1 match")]
    [TestCase("missing", "No matches")]
    public void Search_ShowsTheNumberOfMatches(string text, string expected)
    {
        Search(text);

        Assert.That(_search.SearchResultText, Is.EqualTo(expected));
    }

    [Test]
    public void Search_MatchesTheNameAndNotThePath()
    {
        var graph = new TestCodeGraph();
        var history = graph.CreateNamespace("History");
        graph.CreateClass("BrushFactory", history, "History.BrushFactory");
        _state.LoadSession(graph, new PresentationState());

        Search("history");

        Assert.Multiple(() =>
        {
            Assert.That(_state.PresentationState.IsSearchHighlighted("History"), Is.True);
            Assert.That(_state.PresentationState.IsSearchHighlighted("BrushFactory"), Is.False);
        });
    }

    [Test]
    public void Search_AnotherGraph_UpdatesTheNumber()
    {
        Search("order");

        LoadClasses("OrderView", "Customer");

        Assert.That(_search.SearchResultText, Is.EqualTo("1 match"));
    }

    [Test]
    public void ClearSearch_RemovesTextNumberAndHighlights()
    {
        Search("view");
        Assert.That(_state.PresentationState.IsSearchHighlighted("OrderView"), Is.True);

        _search.ClearSearchCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_search.SearchText, Is.Empty);
            Assert.That(_search.SearchResultText, Is.Empty);
            Assert.That(_state.PresentationState.IsSearchHighlighted("OrderView"), Is.False);
        });
    }

    private void LoadClasses(params string[] names)
    {
        var graph = new TestCodeGraph();
        foreach (var name in names)
        {
            graph.CreateClass(name);
        }

        _state.LoadSession(graph, new PresentationState());
    }

    /// <summary>Sets the text and waits until the delay for typing has passed.</summary>
    private void Search(string text)
    {
        _search.SearchText = text;
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Normal, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        _search.PropertyChanged += (_, _) => frame.Continue = false;
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }
}
