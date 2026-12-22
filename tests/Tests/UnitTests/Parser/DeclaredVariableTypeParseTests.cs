using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CodeParserTests.UnitTests.Parser;

/// <summary>
///     Types that are named (or inferred with "var") where a variable is declared outside of an ordinary
///     local declaration statement, and types named by a case label. Each subject is static and takes no
///     Token in its signature, so the declaration is the only possible source of the edge.
/// </summary>
[TestFixture]
public class DeclaredVariableTypeParseTests : InMemoryParseTestBase
{
    protected override string Code => """
                                      using System;

                                      namespace Demo;

                                      public class Token : IDisposable
                                      {
                                          public Token Next => null;
                                          public void Dispose() { }
                                          public class Nested { }
                                      }

                                      public enum Color { Red }

                                      public static class Source
                                      {
                                          public static bool Try(out Token token) { token = null; return true; }
                                          public static Token Get() => null;
                                      }

                                      public static class Subject
                                      {
                                          public static void OutExplicit() { Source.Try(out Token token); }
                                          public static void OutVar() { Source.Try(out var token); }
                                          public static void OutInLambda() { Action action = () => Source.Try(out Token token); }
                                          public static void For() { for (Token t = Source.Get(); ; ) { } }
                                          public static void Local() { Token t = Source.Get(); }
                                          public static void Using() { using (Token t = Source.Get()) { } }
                                          public static void UsingDeclaration() { using var t = Source.Get(); }
                                          public static void Deconstruction() { (Token t, int i) = (Source.Get(), 1); }
                                          public static int Case(object o) { switch (o) { case Token: return 1; default: return 0; } }
                                          public static int CaseNested(object o) { switch (o) { case Token.Nested: return 1; default: return 0; } }
                                          public static int ArmNested(object o) => o switch { Token.Nested => 1, _ => 0 };
                                          public static int CaseConstant(Color c) { switch (c) { case Color.Red: return 1; default: return 0; } }
                                          public static void OutInt() { int.TryParse("1", out var number); }
                                      }
                                      """;

    [TestCase("OutExplicit")]
    [TestCase("OutVar")]
    [TestCase("OutInLambda")]
    [TestCase("For")]
    [TestCase("Local")]
    [TestCase("Using")]
    [TestCase("UsingDeclaration")]
    [TestCase("Deconstruction")]
    [TestCase("Case")]
    public void DeclaredType_IsUsed(string method)
    {
        Assert.That(RelsOf(RelationshipType.Uses), Does.Contain($"Subject.{method} -> Token"));
    }

    [TestCase("CaseNested")]
    [TestCase("ArmNested")]
    public void QualifiedTypeName_IsUsed(string method)
    {
        // "Token.Nested" is a member access in this position, not a type syntax.
        Assert.That(RelsOf(RelationshipType.Uses), Does.Contain($"Subject.{method} -> Token.Nested"));
    }

    [Test]
    public void ConstantCaseLabel_IsOnlyTheUseOfTheConstant()
    {
        Assert.That(RelsOf(RelationshipType.Uses).Where(r => r.StartsWith("Subject.CaseConstant ")),
            Is.EquivalentTo(new[] { "Subject.CaseConstant -> Color" }));
    }

    [Test]
    public void ExternalType_AddsNothing()
    {
        Assert.That(RelsOf(RelationshipType.Uses).Where(r => r.StartsWith("Subject.OutInt ")), Is.Empty);
    }
}
