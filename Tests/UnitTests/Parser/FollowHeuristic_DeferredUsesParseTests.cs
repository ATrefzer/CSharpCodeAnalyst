using CSharpCodeAnalyst.CodeGraph.Exploration;

namespace CodeParserTests.UnitTests.Parser;

/// <summary>
///     FollowIncomingCallsHeuristically &amp; FindIncomingCalls: methods reached via a lambda body
///     (<c>() => Target()</c>) or passed as a method group (<c>Action a = Target</c>) carry "Uses"
///     edges rather than "Calls". The explorer surfaces those wiring sites as terminal endpoints
///     so callbacks do not look unused, without falsely walking callers of the wiring site as a
///     call chain.
/// </summary>
[TestFixture]
public class FollowHeuristic_DeferredUsesParseTests : InMemoryFollowIncomingCallsTestBase
{
    protected override string Code => """
                                     using System;

                                     namespace FollowHeuristic.DeferredUses;

                                     public class Worker
                                     {
                                         public Action? SavedAction { get; set; }

                                         public void Bootstrap()
                                         {
                                             WireLambda();
                                             WireMethodGroup();
                                         }

                                         public void WireLambda()
                                         {
                                             SavedAction = () => Step();
                                         }

                                         public void WireMethodGroup()
                                         {
                                             SavedAction = Leaf;
                                         }

                                         public void Step()
                                         {
                                             Leaf();
                                         }

                                         public void Leaf() { }
                                     }
                                     """;

    [Test]
    public void FollowIncomingCalls_IncludesLambdaAndMethodGroupWiringSitesWithoutRecursingPastThem()
    {
        var result = FollowIncomingCalls("Worker.Leaf");

        // Leaf <-(Calls)- Step <-(Uses)- WireLambda (stops here!)
        // Leaf <-(Uses)- WireMethodGroup (stops here!)
        // Bootstrap calls WireLambda and WireMethodGroup, so it must NOT appear in the call chain.
        Assert.That(RelationshipsOf(result), Is.EquivalentTo(new[]
        {
            "Worker.Step -(Calls)-> Worker.Leaf",
            "Worker.WireLambda -(Uses)-> Worker.Step",
            "Worker.WireMethodGroup -(Uses)-> Worker.Leaf"
        }));

        Assert.That(ElementsOf(result), Is.EquivalentTo(new[]
        {
            "Worker.Leaf", "Worker.Step", "Worker.WireLambda", "Worker.WireMethodGroup"
        }));
    }

    [Test]
    public void FindIncomingCalls_SingleHopIncludesDeferredUses()
    {
        var explorer = new CodeGraphExplorer();
        explorer.LoadCodeGraph(Graph);

        var leaf = Graph.Nodes.Values.Single(e => PathOf(e) == "Worker.Leaf");
        var result = explorer.FindIncomingCalls(leaf.Id);

        Assert.That(RelationshipsOf(result), Is.EquivalentTo(new[]
        {
            "Worker.Step -(Calls)-> Worker.Leaf",
            "Worker.WireMethodGroup -(Uses)-> Worker.Leaf"
        }));

        Assert.That(ElementsOf(result), Is.EquivalentTo(new[]
        {
            "Worker.Step", "Worker.WireMethodGroup"
        }));
    }
}
