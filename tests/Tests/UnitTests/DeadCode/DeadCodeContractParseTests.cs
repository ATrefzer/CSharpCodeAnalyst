using CodeParserTests.UnitTests.Parser;
using CSharpCodeAnalyst.CodeGraph.Algorithms.DeadCode;

namespace CodeParserTests.UnitTests.DeadCode;

/// <summary>
///     Contracts whose implementation is easily mistaken for dead code, against a real parse result. Every
///     type is internal: without the contract each of these members would be a finding of the highest
///     confidence.
/// </summary>
[TestFixture]
public class DeadCodeContractParseTests : InMemoryParseTestBase
{
    protected override string Code => """
                                      using System;

                                      namespace Demo;

                                      // The parser puts the contracts of a property on its accessors.
                                      internal class DomainException : Exception
                                      {
                                          public override string Message => "x";
                                          public override string? HelpLink { get; set; }
                                      }

                                      internal interface IHas { int Value { get; set; } }
                                      internal class Has : IHas { public int Value { get; set; } }

                                      // The framework calls the abstract member and runs the override.
                                      internal abstract class CommandBase : IDisposable
                                      {
                                          public abstract void Dispose();
                                      }
                                      internal class Middle : CommandBase { public override void Dispose() { } }
                                      internal class Leaf : Middle { public override void Dispose() { } }

                                      // The base class satisfies the interface of the derived class.
                                      internal interface IRun { void Run(); void NeverCalled(); }
                                      internal class RunBase { public void Run() { } public void NeverCalled() { } }
                                      internal class Runner : RunBase, IRun { }

                                      public class Program
                                      {
                                          public static void Main()
                                          {
                                              object[] alive = [new DomainException(), new Has(), new Middle(), new Leaf()];
                                              IRun runner = new Runner();
                                              runner.Run();
                                          }
                                      }
                                      """;

    private DeadCodeFinding? FindingFor(string path)
    {
        return DeadCodeAnalysis.Calculate(Graph, ExternalContracts).SingleOrDefault(f => PathOf(f.Element) == path);
    }

    [TestCase("DomainException.Message", "Exception.Message")]
    [TestCase("DomainException.HelpLink", "Exception.HelpLink")]
    public void OverriddenFrameworkProperty_IsReportedWithItsContract(string path, string contract)
    {
        var finding = FindingFor(path);

        Assert.Multiple(() =>
        {
            Assert.That(finding?.ExternalContract, Is.EqualTo(contract));
            Assert.That(finding?.Confidence, Is.EqualTo(DeadCodeConfidence.Low));
        });
    }

    [Test]
    public void PropertyOfAnUncalledContract_IsLinkedPropertyToProperty()
    {
        var contract = FindingFor("IHas.Value");
        var implementation = FindingFor("Has.Value");

        Assert.Multiple(() =>
        {
            Assert.That(contract?.Hints, Is.EqualTo(DeadCodeHint.ContractNeverCalled));
            Assert.That(contract?.RelatedMembers.Select(PathOf), Is.EqualTo(new[] { "Has.Value" }));
            Assert.That(implementation?.Hints, Is.EqualTo(DeadCodeHint.ImplementsDeadContract));
            Assert.That(implementation?.RelatedMembers.Select(PathOf), Is.EqualTo(new[] { "IHas.Value" }));
        });
    }

    [TestCase("CommandBase.Dispose")]
    [TestCase("Middle.Dispose")]
    [TestCase("Leaf.Dispose")]
    public void OverrideBelowAFrameworkContract_IsReportedWithTheContract(string path)
    {
        var finding = FindingFor(path);

        Assert.Multiple(() =>
        {
            Assert.That(finding?.ExternalContract, Is.EqualTo("IDisposable.Dispose"));
            Assert.That(finding?.Confidence, Is.EqualTo(DeadCodeConfidence.Low));
        });
    }

    [Test]
    public void InheritedMemberCalledThroughTheInterface_IsAlive()
    {
        Assert.That(FindingFor("RunBase.Run"), Is.Null);
    }

    [Test]
    public void InheritedMemberOfAnUncalledInterfaceMember_IsReportedWithTheContract()
    {
        var finding = FindingFor("RunBase.NeverCalled");

        Assert.Multiple(() =>
        {
            Assert.That(finding?.Hints, Is.EqualTo(DeadCodeHint.ImplementsDeadContract));
            Assert.That(finding?.RelatedMembers.Select(PathOf), Is.EqualTo(new[] { "IRun.NeverCalled" }));
        });
    }
}
