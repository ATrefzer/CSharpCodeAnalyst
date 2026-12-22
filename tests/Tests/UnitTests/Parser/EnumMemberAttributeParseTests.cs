using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CodeParserTests.UnitTests.Parser;

/// <summary>
///     Attributes on enum members: "[Category(Names.Upload)] Upload". Enum members are no code elements, so
///     the enum owns the dependencies - like it owns those of the member initializers.
/// </summary>
[TestFixture]
public class EnumMemberAttributeParseTests : InMemoryParseTestBase
{
    protected override string Code => """
                                      using System;

                                      namespace Demo;

                                      public static class Names
                                      {
                                          public const string Upload = "Upload";
                                      }

                                      public class Token { }

                                      public class CategoryAttribute : Attribute
                                      {
                                          public CategoryAttribute(string name) { }
                                          public Type Kind { get; set; }
                                      }

                                      public class OwnAttribute : Attribute { }

                                      [Own]
                                      public enum Job
                                      {
                                          None,
                                          [Category(Names.Upload, Kind = typeof(Token))]
                                          Upload
                                      }
                                      """;

    [Test]
    public void AttributeType_IsUsedByTheEnum()
    {
        Assert.That(RelsOf(RelationshipType.UsesAttribute),
            Is.EquivalentTo(new[] { "Job -> CategoryAttribute", "Job -> OwnAttribute" }));
    }

    [Test]
    public void AttributeArguments_AreUsedByTheEnum()
    {
        Assert.Multiple(() =>
        {
            Assert.That(RelsOf(RelationshipType.Uses), Does.Contain("Job -> Names.Upload"));
            Assert.That(RelsOf(RelationshipType.Uses), Does.Contain("Job -> Token"));
        });
    }

    [Test]
    public void AttributeConstructorAndNamedArgument_AreCalledByTheEnum()
    {
        Assert.Multiple(() =>
        {
            Assert.That(RelsOf(RelationshipType.Calls), Does.Contain("Job -> CategoryAttribute..ctor"));
            Assert.That(RelsOf(RelationshipType.Calls), Does.Contain("Job -> CategoryAttribute.Kind.set_Kind"));
        });
    }

    [Test]
    public void OnlyTheEnumsOwnAttribute_DecoratesTheEnum()
    {
        var job = Graph.Nodes.Values.Single(n => n.Name == "Job");
        Assert.That(job.Attributes, Is.EquivalentTo(new[] { "OwnAttribute" }));
    }
}
