using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CodeParserTests.UnitTests.Parser;

/// <summary>
///     "class Derived : Base, IRun" with the members declared in Base. Base does not know the interface, so
///     there is no edge between the members, and the call tracing used to stop at Base. It has to reach the
///     callers going through the interface, and show the types that connect the two sides.
/// </summary>
[TestFixture]
public class FollowHeuristic_InheritedImplementationParseTests : InMemoryFollowIncomingCallsTestBase
{
    protected override string Code => """
                                      using System;

                                      namespace Demo;

                                      public interface IRun
                                      {
                                          void Run();
                                          int Value { get; }
                                          event EventHandler? Done;
                                      }

                                      public interface IRunMore : IRun { }

                                      public class Base
                                      {
                                          public void Run() { Helper.Work(); }
                                          public int Value => Helper.Compute();
                                          public event EventHandler? Done;
                                          public void Fire() { Done?.Invoke(this, EventArgs.Empty); }
                                      }

                                      public class Middle : Base { }
                                      public class Derived : Middle, IRunMore { }

                                      public static class Helper
                                      {
                                          public static void Work() { }
                                          public static int Compute() => 1;
                                          public static void Handled() { }
                                          public static void SiblingWork() { }
                                      }

                                      public class Caller
                                      {
                                          private readonly IRun _run = new Derived();
                                          public void Go() { _run.Run(); }
                                          public int Read() => _run.Value;
                                          public void Subscribe() { _run.Done += OnDone; }
                                          private void OnDone(object? sender, EventArgs e) { Helper.Handled(); }
                                      }

                                      public static class Publisher
                                      {
                                          public static void Publish(Derived derived) { derived.Fire(); }
                                      }

                                      public interface ISiblingRun { void Execute(); }
                                      public class SiblingBase { public virtual void Execute() { } }
                                      public class ImplementingBranch : SiblingBase, ISiblingRun { }
                                      public class UnrelatedBranch : SiblingBase
                                      {
                                          public override void Execute() { Helper.SiblingWork(); }
                                      }
                                      public class SiblingCaller
                                      {
                                          public void Call(ISiblingRun r) { r.Execute(); }
                                      }
                                      """;

    /// <summary>The types between Base and IRun, as the graph knows them.</summary>
    private static readonly string[] Route =
    [
        "Middle -(Inherits)-> Base",
        "Derived -(Inherits)-> Middle",
        "Derived -(Implements)-> IRunMore",
        "IRunMore -(Implements)-> IRun"
    ];

    [TestCase("Helper.Work", "Caller.Go")]
    [TestCase("Helper.Compute", "Caller.Read")]
    [TestCase("Helper.Handled", "Publisher.Publish")]
    public void Trace_ReachesTheOtherSideOfTheInterface(string origin, string expected)
    {
        Assert.That(ElementsOf(FollowIncomingCalls(origin)), Does.Contain(expected));
    }

    [Test]
    public void Trace_ShowsTheTypesThatConnectTheMembers()
    {
        var result = FollowIncomingCalls("Helper.Work");

        Assert.Multiple(() =>
        {
            Assert.That(RelationshipsOf(result), Is.EquivalentTo(Route.Concat(
            [
                "Base.Run -(Calls)-> Helper.Work",
                "Caller.Go -(Calls)-> IRun.Run"
            ])));
            Assert.That(ElementsOf(result), Is.EquivalentTo(new[]
            {
                "Helper.Work", "Base.Run", "Base", "Middle", "Derived", "IRunMore", "IRun", "IRun.Run", "Caller.Go"
            }));
        });
    }

    [Test]
    public void FindAbstractions_ReachesTheInterfaceMember()
    {
        var result = CreateExplorer().FindAbstractions(IdOf("Base.Run"));

        Assert.That(ElementsOf(result), Does.Contain("IRun.Run"));
        Assert.That(RelationshipsOf(result), Is.EquivalentTo(Route));
    }

    [Test]
    public void FindSpecializations_ReachesTheInheritedMember()
    {
        var result = CreateExplorer().FindSpecializations(IdOf("IRun.Run"));

        Assert.That(ElementsOf(result), Does.Contain("Base.Run"));
        Assert.That(RelationshipsOf(result), Is.EquivalentTo(Route));
    }

    [Test]
    public void Trace_StopsWhenTheConnectionWasCut()
    {
        // What the refactoring simulation does when the user deletes the edge.
        var derived = Graph.Nodes[IdOf("Derived")];
        var cut = derived.Relationships.Single(r => r.Type == RelationshipType.Implements);
        derived.Relationships.Remove(cut);
        try
        {
            Assert.That(ElementsOf(FollowIncomingCalls("Helper.Work")), Is.EquivalentTo(new[] { "Helper.Work", "Base.Run" }));
        }
        finally
        {
            derived.Relationships.Add(cut);
        }
    }

    [Test]
    public void Trace_FromUnrelatedOverride_DoesNotCrossThroughForbiddenSiblingBranch()
    {
        // ImplementingBranch satisfies ISiblingRun via SiblingBase.Execute, while UnrelatedBranch overrides
        // SiblingBase.Execute without implementing ISiblingRun. A call to ISiblingRun.Execute can never
        // dispatch to UnrelatedBranch.Execute.
        var found = ElementsOf(FollowIncomingCalls("Helper.SiblingWork"));

        Assert.Multiple(() =>
        {
            Assert.That(found, Does.Contain("UnrelatedBranch.Execute"));
            Assert.That(found, Does.Not.Contain("SiblingCaller.Call"));
            Assert.That(found, Does.Not.Contain("ISiblingRun.Execute"));
            Assert.That(found, Does.Not.Contain("ImplementingBranch"));
        });
    }
}
