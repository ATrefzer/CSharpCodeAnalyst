using CodeParserTests.Helper;
using CSharpCodeAnalyst.CodeGraph.Graph;
using EventRegistrationAnalyzer = CSharpCodeAnalyst.Analyzers.EventRegistration.Analyzer;

namespace CodeParserTests.UnitTests.Analyzers;

/// <summary>
///     Which handlers the Event Registration analyzer reports as an imbalance (registered but never
///     unregistered, or the other way round).
/// </summary>
[TestFixture]
public class EventRegistrationAnalyzerTests
{
    [Test]
    public void RegistrationWithoutUnregistration_IsReported()
    {
        var (graph, handler, evt) = CreateHandler(RelationshipAttribute.EventRegistration);

        var results = EventRegistrationAnalyzer.FindImbalances(graph);

        Assert.That(results.Select(r => (r.Handler.Id, r.Event.Id)), Is.EquivalentTo(new[] { (handler.Id, evt.Id) }));
    }

    [Test]
    public void RegistrationAndUnregistration_IsBalanced()
    {
        var (graph, _, _) = CreateHandler(RelationshipAttribute.EventRegistration | RelationshipAttribute.EventUnregistration);

        Assert.That(EventRegistrationAnalyzer.FindImbalances(graph), Is.Empty);
    }

    /// <summary>
    ///     A Qt connection (doxygen import) is a Handles edge without registration attributes: a missing
    ///     disconnect is the normal case there, not a leak. Such an edge must not be reported.
    /// </summary>
    [Test]
    public void AHandlerWithoutTrackedRegistration_IsNotReported()
    {
        var (graph, _, _) = CreateHandler(RelationshipAttribute.None);

        Assert.That(EventRegistrationAnalyzer.FindImbalances(graph), Is.Empty);
    }

    private static (TestCodeGraph Graph, CodeElement Handler, CodeElement Event) CreateHandler(RelationshipAttribute attributes)
    {
        var graph = new TestCodeGraph();
        var source = graph.CreateClass("Source");
        var evt = graph.CreateEvent("Source.Changed", source);
        var receiver = graph.CreateClass("Receiver");
        var handler = graph.CreateMethod("Receiver.OnChanged", receiver);
        handler.Relationships.Add(new Relationship(handler.Id, evt.Id, RelationshipType.Handles, attributes));
        return (graph, handler, evt);
    }
}
