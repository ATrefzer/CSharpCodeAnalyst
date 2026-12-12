using CSharpCodeAnalyst.CodeGraph.Exploration;
using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CodeParserTests.UnitTests.Import;

/// <summary>
///     Pins the clangd mapping against real clangd-indexer output for the handcrafted TestSuiteClangd
///     library, while the hand-written YAML in ClangdYamlConverterTests and ClangdQtSignalSlotTests pins
///     single rules. Runs from the recorded index in TestData (no Docker, Qt or clangd needed); the Qt
///     step reads the fixture sources from the checkout. To re-record after changing the fixture, run
///     TestSuiteClangd/record.ps1 and update the expectations below.
///     <para>
///         The source root is the whole fixture, which includes the build directory with moc's output.
///         Known gap, deliberately not pinned here: a local class lands in the global namespace.
///     </para>
/// </summary>
[TestFixture]
public class ClangdFixtureApprovalTests
{
    [OneTimeSetUp]
    public void SetUp()
    {
        _graph = ClangdFixture.Convert(sourceRoot: "").Graph;
    }

    private CodeGraph _graph = null!;

    private CodeElement Element(string fullName)
    {
        return _graph.Nodes.Values.Single(e => e.FullName == "Fixture." + fullName);
    }

    private IEnumerable<CodeElement> Elements(string fullName)
    {
        return _graph.Nodes.Values.Where(e => e.FullName == "Fixture." + fullName);
    }

    private HashSet<string> Outgoing(string sourceFullName)
    {
        return Elements(sourceFullName)
            .SelectMany(source => source.Relationships)
            .Select(r => $"{r.Type} {_graph.Nodes[r.TargetId].FullName["Fixture.".Length..]}" +
                         (r.Attributes == RelationshipAttribute.None ? "" : $" [{r.Attributes}]"))
            .ToHashSet();
    }

    private Relationship Single(string sourceFullName, RelationshipType type, string targetFullName)
    {
        var target = Element(targetFullName);
        return Element(sourceFullName).Relationships.Single(r => r.Type == type && r.TargetId == target.Id);
    }

    [Test]
    public void QtSignals_AreEvents_SlotsAndPlainMethodsStayMethods()
    {
        Assert.That(Elements("demo.Sensor.valueChanged").Single().ElementType, Is.EqualTo(CodeElementType.Event));
        Assert.That(Elements("demo.Sensor.overloaded").Select(e => e.ElementType), Is.EqualTo(new[] { CodeElementType.Event, CodeElementType.Event }));
        Assert.That(Element("demo.Sensor.calibrated").ElementType, Is.EqualTo(CodeElementType.Event), "Q_SIGNAL outside a signals: section");
        Assert.That(Element("demo.Display.forwarded").ElementType, Is.EqualTo(CodeElementType.Event));

        Assert.That(Element("demo.Display.showValue").ElementType, Is.EqualTo(CodeElementType.Method));
        Assert.That(Element("demo.Sensor.reset").ElementType, Is.EqualTo(CodeElementType.Method));
        Assert.That(Element("demo.Sensor.measure").ElementType, Is.EqualTo(CodeElementType.Method));
    }

    [Test]
    public void QtEmit_BecomesInvokes_WithAndWithoutTheEmitKeyword()
    {
        Assert.That(Outgoing("demo.Sensor.measure"), Is.EquivalentTo(new[]
        {
            "Invokes demo.Sensor.valueChanged",
            "Invokes demo.Sensor.overloaded",
            "Invokes demo.Sensor.calibrated",
            "Uses demo.Sensor",
            "Uses demo.Sensor.m_last"
        }));
    }

    [Test]
    public void QtConnect_RegistersSignals_PassesSlotsWithoutCallingThem_AndKeepsTheGenuineCall()
    {
        Assert.That(Outgoing("demo.Controller.wire"), Is.EquivalentTo(new[]
        {
            "Uses demo.Sensor.valueChanged [EventRegistration]",
            "Uses demo.Sensor.overloaded [EventRegistration]",
            "Uses demo.Sensor.calibrated [EventRegistration]",
            "Uses demo.Display.showValue [IsMethodGroup]",
            "Uses demo.Display.forwarded [IsMethodGroup]",
            "Uses demo.Display.onSensorDestroyed [IsMethodGroup]",
            "Uses demo._free.logCalibration [IsMethodGroup]",
            "Calls demo.Display.showValue",
            "Calls demo.Display.refresh", // inside the lambda slot
            "Calls demo.Controller.sensor",
            "Calls demo.Controller.display",
            "Uses demo.Controller",
            "Uses demo.Controller.m_sensor",
            "Uses demo.Controller.m_display",
            "Uses demo.Sensor",
            "Uses demo.Display"
        }));

        // Only the direct call in the last line stays a call; both connect sites are Uses.
        Assert.That(Single("demo.Controller.wire", RelationshipType.Calls, "demo.Display.showValue").SourceLocations.Select(l => l.Line),
            Is.EqualTo(new[] { 45 }));
        Assert.That(Single("demo.Controller.wire", RelationshipType.Uses, "demo.Display.showValue").SourceLocations.Select(l => l.Line),
            Is.EquivalentTo(new[] { 27, 39 }));
    }

    [Test]
    public void QtConnect_SlotsHandleTheirSignals_ExceptForAnExternalSignal()
    {
        Assert.That(Outgoing("demo.Display.showValue"), Is.SupersetOf(new[]
        {
            "Handles demo.Sensor.valueChanged",
            "Handles demo.Sensor.overloaded" // selected with qOverload<int>
        }));
        Assert.That(Outgoing("demo.Display.forwarded"), Does.Contain("Handles demo.Sensor.valueChanged"), "signal forwarding");
        Assert.That(Outgoing("demo._free.logCalibration"), Does.Contain("Handles demo.Sensor.calibrated"), "three-argument connect");

        // Connected to QObject::destroyed, which is not part of the graph.
        Assert.That(Outgoing("demo.Display.onSensorDestroyed").Where(r => r.StartsWith("Handles")), Is.Empty);
    }

    [Test]
    public void FindIncomingCalls_LeavesTheConnectSitesOut_LikeCSharpEventSubscriptions()
    {
        // The wiring in wire()/unwire() does not call showValue; the call chain runs through
        // Handles -> Event <- Invokes. Only the genuine direct call remains an incoming call.
        var explorer = new CodeGraphExplorer();
        explorer.LoadCodeGraph(_graph);

        var incoming = explorer.FindIncomingCalls(Element("demo.Display.showValue").Id);
        Assert.That(incoming.Relationships.Select(r => $"{_graph.Nodes[r.SourceId].Name} {r.Type}"), Is.EquivalentTo(new[] { "wire Calls" }));

        // A slot connected to an external signal (QObject::destroyed) has no Handles edge to follow:
        // the connect site stays visible as its only entry point, as for C# handlers of external events.
        var external = explorer.FindIncomingCalls(Element("demo.Display.onSensorDestroyed").Id);
        Assert.That(external.Elements.Select(e => e.Name), Is.EquivalentTo(new[] { "wire" }));
    }

    [Test]
    public void QtDisconnect_UnregistersTheSignal_WithoutHandlesOrCalls()
    {
        Assert.That(Outgoing("demo.Controller.unwire"), Is.EquivalentTo(new[]
        {
            "Uses demo.Sensor.valueChanged [EventUnregistration]",
            "Uses demo.Display.showValue [IsMethodGroup]",
            "Uses demo.Controller",
            "Uses demo.Controller.m_sensor",
            "Uses demo.Controller.m_display",
            "Uses demo.Sensor",
            "Uses demo.Display"
        }));
    }

    [Test]
    public void MocOutput_StaysOutOfTheGraph_ThoughTheBuildDirectoryIsInsideTheSourceRoot()
    {
        string[] mocMembers = ["qt_static_metacall", "qt_metacall", "qt_metacast", "metaObject", "staticMetaObject"];
        Assert.That(_graph.Nodes.Values.Where(e => mocMembers.Contains(e.Name) || e.Name.StartsWith("qt_meta_")).Select(e => e.FullName), Is.Empty);

        // The signal bodies moc generates reference staticMetaObject: no edges from signals.
        Assert.That(Outgoing("demo.Sensor.valueChanged"), Is.Empty);
        Assert.That(Outgoing("demo.Display.forwarded"), Is.EquivalentTo(new[] { "Handles demo.Sensor.valueChanged" }));

        // Nothing "calls" a slot behind the scenes: only wire's direct call and the two connects remain.
        var showValue = Element("demo.Display.showValue");
        var incoming = _graph.Nodes.Values.SelectMany(e => e.Relationships).Where(r => r.TargetId == showValue.Id)
            .Select(r => $"{_graph.Nodes[r.SourceId].Name} {r.Type}");
        Assert.That(incoming, Is.EquivalentTo(new[] { "wire Calls", "wire Uses", "unwire Uses" }));
    }

    [Test]
    public void TypeAliasUsages_LiftToTheTypeTheAliasNames()
    {
        // int useEverything(const PointList& points, PointPtr owned) - both aliases name Point.
        var uses = Single("geo._free.useEverything", RelationshipType.Uses, "geo.Point").SourceLocations;
        Assert.That(uses.Where(l => l.Line == 106).Select(l => l.Column), Is.EquivalentTo(new[] { 25, 44 }));
        Assert.That(_graph.Nodes.Values.Any(e => e.Name is "PointList" or "PointPtr"), Is.False);
    }

    [Test]
    public void EnumConstants_LiftToTheirEnum_OrToTheClassOfAnAnonymousEnum()
    {
        Assert.That(_graph.Nodes.Values.Any(e => e.Name is "Red" or "Fast" or "MaxColors"), Is.False);

        // Blue (unscoped), Mode::Fast/Slow (scoped), Palette::MaxColors (anonymous enum in a class).
        Assert.That(Outgoing("geo._free.useEverything"), Is.SupersetOf(new[] { "Uses geo.Color", "Uses geo.Mode", "Uses geo.Palette" }));
        Assert.That(Outgoing("geo.Point.color"), Does.Contain("Uses geo.Color"));
        Assert.That(Single("geo.Palette.capacity", RelationshipType.Uses, "geo.Palette").SourceLocations.Select(l => l.Line), Does.Contain(59),
            "return MaxColors;");
    }

    [Test]
    public void MembersFindTheirOwner_AnonymousUnion_Specializations_LocalClass()
    {
        Assert.That(Element("geo.Packet.raw").Parent!.FullName, Is.EqualTo("Fixture.geo.Packet"));
        Assert.That(Element("geo.Packet.value").Parent!.FullName, Is.EqualTo("Fixture.geo.Packet"));

        // Partial specializations: the written args ("<Box<S>>") differ from the canonical member Scope.
        Assert.That(Element("geo.Codec<Box<S>>.put").Parent!.FullName, Is.EqualTo("Fixture.geo.Codec<Box<S>>"));
        Assert.That(Element("geo.Codec<std::pair<K,V>>.put").Parent!.FullName, Is.EqualTo("Fixture.geo.Codec<std::pair<K,V>>"));

        // Explicitly specialized Cache<Point>::reset has no class symbol: it joins the primary template.
        Assert.That(Elements("geo.Cache.reset").Count(), Is.EqualTo(2));

        // A class declared inside Sorter::sort.
        Assert.That(Element("global.ByLength.operator()").Parent!.FullName, Is.EqualTo("Fixture.global.ByLength"));

        Assert.That(_graph.Nodes.Values.Where(e => e.ElementType == CodeElementType.Namespace).Select(e => e.Name),
            Is.EquivalentTo(new[] { "demo", "geo", CodeElement.GlobalNamespaceName }));
    }

    [Test]
    public void Constructors_CallsAndCreates_InheritanceAndOverrides()
    {
        Assert.That(Outgoing("geo._free.makePoint"), Is.SupersetOf(new[] { "Calls geo.Point.Point", "Creates geo.Point" }));

        // Factory methods of the class itself create it as well.
        Assert.That(Outgoing("geo.Point.origin"), Is.SupersetOf(new[] { "Calls geo.Point.Point", "Creates geo.Point" }));
        Assert.That(Outgoing("geo.Point.create"), Is.SupersetOf(new[] { "Calls geo.Point.Point", "Creates geo.Point" }));

        // Base and delegating constructor calls: Calls, but nothing is created.
        Assert.That(Outgoing("geo.Point3.Point3"), Does.Contain("Calls geo.Point.Point").And.Not.Contain("Creates geo.Point"));
        Assert.That(Outgoing("geo.Point.Point"), Does.Contain("Calls geo.Point.Point").And.Not.Contain("Creates geo.Point"));

        Assert.That(Outgoing("geo.Point3"), Does.Contain("Inherits geo.Point"));
        Assert.That(Outgoing("geo.Square"), Does.Contain("Inherits geo.Shape"));
        Assert.That(Outgoing("geo.Square.area"), Does.Contain("Overrides geo.Shape.area"));
    }

    [Test]
    public void FunctionsPassedWithoutACall_AreUsesWithIsMethodGroup()
    {
        // std::thread thread(&Worker::run, this);  std::bind(&Worker::run, this);  registerCallback(&onEvent);
        Assert.That(Outgoing("geo.Worker.start"), Is.EquivalentTo(new[] { "Uses geo.Worker.run [IsMethodGroup]", "Uses geo.Worker" }));
        Assert.That(Outgoing("geo._free.useEverything"), Does.Contain("Uses geo._free.onEvent [IsMethodGroup]")
            .And.Contain("Calls geo._free.registerCallback")
            .And.Not.Contain("Calls geo._free.onEvent"));

        // Genuine calls nearby are untouched, including the call through the lambda slot in wire().
        Assert.That(Outgoing("global.ByLength.operator()"), Does.Contain("Calls geo.Point.length"));
        Assert.That(Outgoing("demo.Controller.wire"), Does.Contain("Calls demo.Display.refresh"));
    }

    [Test]
    public void SourceRootWithoutTheHeaders_DropsTheirClasses_InsteadOfTurningThemIntoNamespaces()
    {
        // Classes are declared in include/, their members defined in src/.
        var (graph, converter) = ClangdFixture.Convert(sourceRoot: "src");

        Assert.That(graph.Nodes.Values.Where(e => e.ElementType == CodeElementType.Namespace).Select(e => e.Name),
            Is.EquivalentTo(new[] { "demo", "geo", CodeElement.GlobalNamespaceName }));
        Assert.That(graph.Nodes.Values.Any(e => e.Name is "Point" or "Sensor" or "Controller"), Is.False);
        Assert.That(graph.Nodes.Values.Single(e => e.Name == "makePoint").FullName, Is.EqualTo("Fixture.geo._free.makePoint"));
        Assert.That(converter.SkippedExternalSymbols, Is.GreaterThan(0));
    }
}
