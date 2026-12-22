using CodeParserTests.Helper;
using CSharpCodeAnalyst.CodeGraph.Algorithms.DeadCode;
using CSharpCodeAnalyst.CodeGraph.Declarations;
using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CodeParserTests.UnitTests.DeadCode;

/// <summary>
///     The confidence of a finding follows three rules: a note about a caller outside the graph makes it
///     low, a direct finding confined to the analyzed code makes it high - unless it is a public property,
///     which reflection reaches anyway -, everything else is medium.
/// </summary>
[TestFixture]
public class DeadCodeConfidenceTests
{
    [SetUp]
    public void SetUp()
    {
        _graph = new TestCodeGraph();
    }

    private TestCodeGraph _graph = null!;

    private void Rel(CodeElement source, CodeElement target, RelationshipType type)
    {
        source.Relationships.Add(new Relationship(source.Id, target.Id, type));
    }

    private DeadCodeConfidence ConfidenceOf(CodeElement element, ExternalContractStore? store = null)
    {
        return DeadCodeAnalysis.Calculate(_graph, store).Single(f => f.Element.Id == element.Id).Confidence;
    }

    /// <summary>A live class holding one used and one unused member - the unused one is the finding.</summary>
    private CodeElement CreateUnusedMember(AccessLevel memberAccess, AccessLevel classAccess = AccessLevel.Public)
    {
        var type = _graph.CreateClass("Widget", accessLevel: classAccess);
        var used = _graph.CreateMethod("Widget.Used", type, AccessLevel.Public);
        var unused = _graph.CreateMethod("Widget.Unused", type, memberAccess);

        var program = _graph.CreateClass("Program");
        var main = _graph.CreateMethod("Main", program);
        Rel(main, used, RelationshipType.Calls);

        return unused;
    }

    [Test]
    public void PrivateMember_IsHighConfidence()
    {
        // Nothing outside the type could call it, and nothing inside does.
        Assert.That(ConfidenceOf(CreateUnusedMember(AccessLevel.Private)), Is.EqualTo(DeadCodeConfidence.High));
    }

    [Test]
    public void InternalMember_IsHighConfidence()
    {
        Assert.That(ConfidenceOf(CreateUnusedMember(AccessLevel.Internal)), Is.EqualTo(DeadCodeConfidence.High));
    }

    [Test]
    public void PublicMember_IsMediumConfidence()
    {
        // A caller could sit in code we never analyzed.
        Assert.That(ConfidenceOf(CreateUnusedMember(AccessLevel.Public)), Is.EqualTo(DeadCodeConfidence.Medium));
    }

    [Test]
    public void ProtectedMember_IsMediumConfidence()
    {
        // A derived class in another assembly could override or call it.
        Assert.That(ConfidenceOf(CreateUnusedMember(AccessLevel.Protected)), Is.EqualTo(DeadCodeConfidence.Medium));
    }

    [Test]
    public void UnknownVisibility_IsMediumConfidence()
    {
        // What every importer other than the C# parser produces. "No information" must not be read as
        // "confined", so the finding cannot reach the top level.
        Assert.That(ConfidenceOf(CreateUnusedMember(AccessLevel.Unknown)), Is.EqualTo(DeadCodeConfidence.Medium));
    }

    [Test]
    public void PublicMemberOfAnInternalClass_IsHighConfidence()
    {
        // The effective reach is what counts: a public method of an internal class cannot be called from
        // another assembly either.
        var unused = CreateUnusedMember(AccessLevel.Public, AccessLevel.Internal);

        Assert.That(ConfidenceOf(unused), Is.EqualTo(DeadCodeConfidence.High));
    }

    [Test]
    public void NoteAboutACallerOutsideTheGraph_IsLowConfidence()
    {
        var type = _graph.CreateClass("Command", accessLevel: AccessLevel.Internal);
        var used = _graph.CreateMethod("Command.Used", type, AccessLevel.Private);
        var execute = _graph.CreateMethod("Command.Execute", type, AccessLevel.Private);

        var program = _graph.CreateClass("Program");
        var main = _graph.CreateMethod("Main", program);
        Rel(main, used, RelationshipType.Calls);

        var store = new ExternalContractStore();
        store.Add(execute.Id, "ICommand.Execute");

        // Private and internal would say "high", but we know the framework calls it - the note wins.
        Assert.That(ConfidenceOf(execute, store), Is.EqualTo(DeadCodeConfidence.Low));
    }

    /// <summary>
    ///     A live internal class with one unused property. Nothing about the class hints at a serializer or
    ///     a binding - neither needs an attribute or an interface.
    /// </summary>
    private CodeElement CreateUnusedProperty(AccessLevel propertyAccess)
    {
        var options = _graph.CreateClass("Options", accessLevel: AccessLevel.Internal);
        var used = _graph.CreateMethod("Options.Used", options, AccessLevel.Public);
        var unused = _graph.CreateProperty("Options.Title", options, propertyAccess);

        var program = _graph.CreateClass("Program");
        var main = _graph.CreateMethod("Main", program);
        Rel(main, used, RelationshipType.Calls);

        return unused;
    }

    /// <summary>A live internal class with a public property of which only one accessor is called.</summary>
    private (CodeElement Getter, CodeElement Setter) CreateHalfUsedProperty(AccessLevel setterAccess, bool callGetter)
    {
        var options = _graph.CreateClass("Options", accessLevel: AccessLevel.Internal);
        var property = _graph.CreateProperty("Options.Title", options, AccessLevel.Public);
        var getter = _graph.CreatePropertyAccessor("Options.get_Title", property, AccessLevel.Public);
        var setter = _graph.CreatePropertyAccessor("Options.set_Title", property, setterAccess);

        var program = _graph.CreateClass("Program");
        var main = _graph.CreateMethod("Main", program);
        Rel(main, callGetter ? getter : setter, RelationshipType.Calls);

        return (getter, setter);
    }

    [Test]
    public void ObsoleteMember_StaysHighConfidence()
    {
        // [Obsolete] argues for deleting the element, not against it - it must not count as a doubt
        // about a caller outside the graph.
        var unused = CreateUnusedMember(AccessLevel.Private);
        unused.Attributes.Add("Obsolete");

        Assert.That(ConfidenceOf(unused), Is.EqualTo(DeadCodeConfidence.High));
    }

    [Test]
    public void UnknownAttributeOnAMember_IsLowConfidence()
    {
        // Everything not on the tooling list keeps the doubt: a custom or framework attribute usually
        // means some runtime finds the element by reflection.
        var unused = CreateUnusedMember(AccessLevel.Private);
        unused.Attributes.Add("Export");

        Assert.That(ConfidenceOf(unused), Is.EqualTo(DeadCodeConfidence.Low));
    }

    [Test]
    public void PublicPropertyOfAnInternalClass_IsNotHighConfidence()
    {
        // A serializer or a XAML {Binding} reads it by reflection and leaves no trace in the graph.
        Assert.That(ConfidenceOf(CreateUnusedProperty(AccessLevel.Public)), Is.EqualTo(DeadCodeConfidence.Medium));
    }

    [Test]
    public void NonPublicProperty_StaysHighConfidence()
    {
        // Serializers and bindings only look at public properties.
        Assert.That(ConfidenceOf(CreateUnusedProperty(AccessLevel.Private)), Is.EqualTo(DeadCodeConfidence.High));
    }

    [Test]
    public void UnusedAccessorOfAPublicProperty_IsNotHighConfidence()
    {
        // The other accessor keeps the property alive, so the finding is the single accessor. Reading by
        // reflection is exactly a call of the getter - it must obey the same rule as the property.
        var (getter, _) = CreateHalfUsedProperty(AccessLevel.Public, false);

        Assert.That(ConfidenceOf(getter), Is.EqualTo(DeadCodeConfidence.Medium));
    }

    [Test]
    public void UnusedPrivateSetterOfAPublicProperty_StaysHighConfidence()
    {
        // "public string X { get; private set; }": public reflection can never write through this one.
        var (_, setter) = CreateHalfUsedProperty(AccessLevel.Private, true);

        Assert.That(ConfidenceOf(setter), Is.EqualTo(DeadCodeConfidence.High));
    }

    [Test]
    public void AttributeOnTheProperty_CountsForASingleDeadAccessor()
    {
        // [JsonPropertyName("x")] sits on the property, the finding is its private setter.
        var (_, setter) = CreateHalfUsedProperty(AccessLevel.Private, true);
        setter.Parent!.Attributes.Add("JsonPropertyNameAttribute");

        var finding = DeadCodeAnalysis.Calculate(_graph).Single(f => f.Element.Id == setter.Id);

        Assert.Multiple(() =>
        {
            Assert.That(finding.Confidence, Is.EqualTo(DeadCodeConfidence.Low));
            Assert.That(finding.Hints.HasFlag(DeadCodeHint.Attributed), Is.True);
            Assert.That(finding.Attributes, Is.EqualTo(new[] { "JsonPropertyNameAttribute" }));
        });
    }

    [Test]
    public void ToolingAttributeOnTheProperty_RaisesNoDoubtForAnAccessor()
    {
        var (_, setter) = CreateHalfUsedProperty(AccessLevel.Private, true);
        setter.Parent!.Attributes.Add("ObsoleteAttribute");

        Assert.That(ConfidenceOf(setter), Is.EqualTo(DeadCodeConfidence.High));
    }
}
