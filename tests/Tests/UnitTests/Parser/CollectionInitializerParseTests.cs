using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CodeParserTests.UnitTests.Parser;

/// <summary>
///     "new Bag { 1, 2 }" calls Bag.Add per element, "new Bag { ["key"] = 1 }" the indexer. Neither is an
///     invocation in the syntax tree, so without these edges an Add reached only this way looks unused.
/// </summary>
[TestFixture]
public class CollectionInitializerParseTests : InMemoryParseTestBase
{
    protected override string Code => """
                                      using System;
                                      using System.Collections;

                                      namespace Demo;

                                      public class Bag : IEnumerable
                                      {
                                          public void Add(int value) { }
                                          public void Add(string key, int value) { }
                                          public int this[string key] { get => 0; set { } }
                                          public IEnumerator GetEnumerator() => null;
                                      }

                                      public class Plain<T> : IEnumerable
                                      {
                                          public IEnumerator GetEnumerator() => null;
                                      }

                                      public static class PlainExtensions
                                      {
                                          public static void Add<T>(this Plain<T> plain, T value) { }
                                      }

                                      public class Owner
                                      {
                                          public Bag Items { get; } = new Bag();
                                          public Bag Replaceable { get; set; }
                                          public int Number { get; set; }
                                      }

                                      public class Subject
                                      {
                                          private Bag _field = new Bag { 1 };

                                          public object Single() => new Bag { 1, 2 };
                                          public object Pair() => new Bag { { "a", 1 } };
                                          public object Indexer() => new Bag { ["a"] = 1 };
                                          public object ViaExtension() => new Plain<int> { 1 };
                                          public object NestedInGetOnly() => new Owner { Items = { 1 } };
                                          public object NestedInSettable() => new Owner { Replaceable = { 1 } };
                                          public object ObjectInitializer() => new Owner { Number = 1 };
                                          public object Array() => new int[] { 1, 2 };
                                          public Func<object> Deferred() => () => new Bag { 1 };
                                      }
                                      """;

    private string[] CalleesOf(string path)
    {
        return Graph.Nodes.Values.Single(n => PathOf(n) == path).Relationships
            .Where(r => r.Type == RelationshipType.Calls)
            .Select(r => PathOf(Graph.Nodes[r.TargetId]))
            .ToArray();
    }

    [TestCase("Subject.Single", "Bag.Add")]
    [TestCase("Subject.Pair", "Bag.Add")]
    [TestCase("Subject._field", "Bag.Add")]
    [TestCase("Subject.Indexer", "Bag.this[].set_Item")]
    [TestCase("Subject.ViaExtension", "PlainExtensions.Add<T>")]
    public void Initializer_CallsTheMemberTheCompilerBinds(string source, string expected)
    {
        Assert.That(CalleesOf(source), Is.EquivalentTo(new[] { expected }));
    }

    [Test]
    public void Overloads_AreTwoDifferentTargets()
    {
        string TargetOf(string path)
        {
            return Graph.Nodes.Values.Single(n => PathOf(n) == path).Relationships
                .Single(r => r.Type == RelationshipType.Calls).TargetId;
        }

        Assert.That(TargetOf("Subject.Single"), Is.Not.EqualTo(TargetOf("Subject.Pair")));
    }

    [TestCase("Subject.NestedInGetOnly", "Owner.Items.get_Items")]
    [TestCase("Subject.NestedInSettable", "Owner.Replaceable.get_Replaceable")]
    public void NestedInitializer_ReadsThePropertyAndFillsTheExistingCollection(string source, string getter)
    {
        Assert.That(CalleesOf(source), Is.EquivalentTo(new[] { getter, "Bag.Add" }));
    }

    [Test]
    public void OtherInitializers_AddNoCall()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CalleesOf("Subject.ObjectInitializer"), Is.EquivalentTo(new[] { "Owner.Number.set_Number" }));
            Assert.That(CalleesOf("Subject.Array"), Is.Empty);
        });
    }

    [Test]
    public void InsideALambda_TheAddIsOnlyUsed()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CalleesOf("Subject.Deferred"), Is.Empty);
            Assert.That(RelsOf(RelationshipType.Uses), Does.Contain("Subject.Deferred -> Bag.Add"));
        });
    }
}
