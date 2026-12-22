using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CodeParserTests.UnitTests.Parser;

/// <summary>
///     Extension blocks (C# 14): "extension(Foo foo) { ... }". The block itself is nameless and no code
///     element, its members hang on the static class. Two blocks may declare members of the same name, and
///     only the receiver tells those apart.
/// </summary>
[TestFixture]
public class ExtensionBlockParseTests : InMemoryParseTestBase
{
    protected override string Code => """
                                      using System.Collections.Generic;

                                      namespace Demo;

                                      public class Foo { }
                                      public class Bar { }
                                      public class FooHelper { }
                                      public class BarHelper { }
                                      public interface IKey { }
                                      public class Key : IKey { }

                                      public static class Ext
                                      {
                                          extension(Foo foo)
                                          {
                                              public int Count { get { new FooHelper(); return 1; } }
                                              public void Go() { new FooHelper(); }
                                              public int this[int index] => index;
                                              public static Foo operator +(Foo a, Foo b) => a;
                                          }

                                          extension(Bar bar)
                                          {
                                              public int Count { get { new BarHelper(); return 2; } }
                                              public void Go() { new BarHelper(); }
                                          }

                                          extension(Foo)
                                          {
                                              public static Foo Make() => new Foo();
                                          }

                                          extension<T>(IEnumerable<T> items) where T : IKey
                                          {
                                              public bool HasNone => true;
                                              public void Visit(int depth) { }
                                          }
                                      }

                                      public class Caller
                                      {
                                          public int ReadFoo(Foo foo) => foo.Count;
                                          public int ReadBar(Bar bar) => bar.Count;
                                          public void GoFoo(Foo foo) => foo.Go();
                                          public void GoBar(Bar bar) => bar.Go();
                                          public void GoBarLowered(Bar bar) => Ext.Go(bar);
                                          public int ReadBarLowered(Bar bar) => Ext.get_Count(bar);
                                          public Foo Make() => Foo.Make();
                                          public int Index(Foo foo) => foo[1];
                                          public Foo Add(Foo foo) => foo + foo;
                                          public bool Generic(List<Key> keys) => keys.HasNone;
                                          public void GenericCall(List<Key> keys) => keys.Visit(1);
                                          public void GenericCallLowered(List<Key> keys) => Ext.Visit(keys, 1);
                                      }
                                      """;

    private CodeElement Method(string path)
    {
        return Graph.Nodes.Values.Single(n => PathOf(n) == path);
    }

    /// <summary>The one member the caller calls, identified by the helper class its body creates.</summary>
    private string CreatedByCalleeOf(string caller)
    {
        var call = Method(caller).Relationships.Single(r => r.Type == RelationshipType.Calls);
        var created = Graph.Nodes[call.TargetId].Relationships.Single(r => r.Type == RelationshipType.Creates);
        return Graph.Nodes[created.TargetId].Name;
    }

    [Test]
    public void SameMemberNameInTwoBlocks_KeepsBothMembers()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PathsOf(CodeElementType.Property).Count(p => p == "Ext.Count"), Is.EqualTo(2));
            Assert.That(PathsOf(CodeElementType.PropertyAccessor).Count(p => p == "Ext.Count.get_Count"), Is.EqualTo(2));
            Assert.That(PathsOf(CodeElementType.Method).Count(p => p == "Ext.Go"), Is.EqualTo(2));
        });
    }

    [TestCase("Caller.ReadFoo", "FooHelper")]
    [TestCase("Caller.ReadBar", "BarHelper")]
    [TestCase("Caller.GoFoo", "FooHelper")]
    [TestCase("Caller.GoBar", "BarHelper")]
    public void Call_ReachesTheMemberOfTheReceiversBlock(string caller, string expectedHelper)
    {
        Assert.That(CreatedByCalleeOf(caller), Is.EqualTo(expectedHelper));
    }

    [TestCase("Caller.GoBarLowered")]
    [TestCase("Caller.ReadBarLowered")]
    public void CallOfTheLoweredStaticMethod_ReachesTheSameMember(string caller)
    {
        Assert.That(CreatedByCalleeOf(caller), Is.EqualTo("BarHelper"));
    }

    [TestCase("Caller.Make -> Ext.Make")]
    [TestCase("Caller.Index -> Ext.this[].get_Item")]
    [TestCase("Caller.Add -> Ext.op_Addition")]
    [TestCase("Caller.Generic -> Ext.HasNone.get_HasNone")]
    [TestCase("Caller.GenericCall -> Ext.Visit")]
    [TestCase("Caller.GenericCallLowered -> Ext.Visit")]
    public void EveryKindOfMember_IsReachedByItsUse(string expected)
    {
        Assert.That(RelsOf(RelationshipType.Calls), Does.Contain(expected));
    }

    [TestCase("Ext.Count -> Foo")]
    [TestCase("Ext.Count -> Bar")]
    [TestCase("Ext.Go -> Foo")]
    [TestCase("Ext.Go -> Bar")]
    [TestCase("Ext.this[] -> Foo")]
    public void ReceiverType_IsUsedByEachMember(string expected)
    {
        Assert.That(RelsOf(RelationshipType.Uses), Does.Contain(expected));
    }

    [TestCase("Ext.HasNone -> IKey")]
    [TestCase("Ext.Visit -> IKey")]
    public void ConstraintOfTheBlock_IsUsedByEachMember(string expected)
    {
        Assert.That(RelsOf(RelationshipType.Uses), Does.Contain(expected));
    }

    [Test]
    public void InstanceMember_IsMarkedAsExtensionCall_StaticMemberIsNot()
    {
        var instance = Method("Caller.GoFoo").Relationships.Single(r => r.Type == RelationshipType.Calls);
        var @static = Method("Caller.Make").Relationships.Single(r => r.Type == RelationshipType.Calls);

        Assert.Multiple(() =>
        {
            Assert.That(instance.Attributes, Is.EqualTo(RelationshipAttribute.IsExtensionMethodCall));
            Assert.That(@static.Attributes, Is.EqualTo(RelationshipAttribute.IsStaticCall));
        });
    }
}
