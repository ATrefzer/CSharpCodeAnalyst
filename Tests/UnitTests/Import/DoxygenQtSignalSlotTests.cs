using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Importers.Doxygen;

namespace CodeParserTests.UnitTests.Import;

/// <summary>
///     Qt signals and slots through the doxygen import. The XML is modelled on what doxygen 1.9.8
///     writes for the source below (sections "signal" / "public-slot" / "private-slot", member kinds
///     "signal" / "slot", body locations as bodyfile/bodystart/bodyend, one plain "references" entry
///     per name a body refers to). The source file is real, because the converter reads the bodies
///     that refer to a signal to tell an emit from a connect.
/// </summary>
[TestFixture]
public class DoxygenQtSignalSlotTests
{
    /// <summary>Line numbers matter: the XML below points into this text.</summary>
    private const string SensorCpp = """
        #include "sensor.h"

        namespace demo {

        Sensor::Sensor(QObject* parent) : QObject(parent) {}

        void Sensor::measure()
        {
            value_ = 42;
            emit valueChanged(value_);
            Q_EMIT finished();
        }

        void Sensor::reset()
        {
            value_ = 0;
        }

        Display::Display(QObject* parent) : QObject(parent) {}

        void Display::attach(Sensor* sensor)
        {
            // New syntax: member function pointers.
            connect(sensor, &Sensor::valueChanged, this, &Display::showValue);
            // Old syntax: strings via macros.
            connect(sensor, SIGNAL(finished()), this, SLOT(onFinished()));
            // Lambda as the slot.
            connect(sensor, &Sensor::finished, this, [this]() { plainHelper(0); });
            // connect(sensor, &Sensor::finished, this, &Display::reset); - commented out, must not count
            QObject::connect(sensor, &Sensor::valueChanged, this, &Display::refreshed);
        }

        void Display::detach(Sensor* sensor)
        {
            disconnect(sensor, &Sensor::valueChanged, this, &Display::showValue);
        }

        void Display::showValue(int value)
        {
            plainHelper(value);
            emit refreshed();
        }

        void Display::onFinished()
        {
        }

        void Display::plainHelper(int value)
        {
            (void)value;
        }

        }
        """;

    private const string MeasureId = "sensor_measure";
    private const string ValueChangedId = "sensor_valueChanged";
    private const string FinishedId = "sensor_finished";
    private const string ResetId = "sensor_reset";
    private const string AttachId = "display_attach";
    private const string DetachId = "display_detach";
    private const string ShowValueId = "display_showValue";
    private const string OnFinishedId = "display_onFinished";
    private const string RefreshedId = "display_refreshed";
    private const string PlainHelperId = "display_plainHelper";

    private string _root = null!;
    private string _xmlDirectory = null!;
    private string _sourceFile = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "DoxygenQtSignalSlotTests_" + Guid.NewGuid().ToString("N"));
        _xmlDirectory = Path.Combine(_root, "xml");
        Directory.CreateDirectory(_xmlDirectory);
        _sourceFile = Path.Combine(_root, "src", "sensor.cpp");
        Directory.CreateDirectory(Path.GetDirectoryName(_sourceFile)!);
        File.WriteAllText(_sourceFile, SensorCpp);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Test]
    public void SignalsAndSlots_AreImported()
    {
        var graph = Convert();

        Assert.Multiple(() =>
        {
            Assert.That(graph.Nodes[ValueChangedId].ElementType, Is.EqualTo(CodeElementType.Event));
            Assert.That(graph.Nodes[FinishedId].ElementType, Is.EqualTo(CodeElementType.Event));
            Assert.That(graph.Nodes[RefreshedId].ElementType, Is.EqualTo(CodeElementType.Event));
            Assert.That(graph.Nodes[ResetId].ElementType, Is.EqualTo(CodeElementType.Method));
            Assert.That(graph.Nodes[ShowValueId].ElementType, Is.EqualTo(CodeElementType.Method));
            Assert.That(graph.Nodes[OnFinishedId].ElementType, Is.EqualTo(CodeElementType.Method));
            Assert.That(graph.Nodes[ShowValueId].MemberRole, Is.EqualTo(MemberRole.Normal));
        });
    }

    [Test]
    public void ASlotsOwnCalls_AreKept()
    {
        // Before signals and slots were imported, the slot and everything it calls was lost.
        var relationships = Relationships(Convert());

        Assert.That(relationships, Does.Contain((ShowValueId, RelationshipType.Calls, PlainHelperId, RelationshipAttribute.None)));
    }

    [Test]
    public void EmitAndQEmit_InvokeTheSignal()
    {
        var relationships = Relationships(Convert());

        Assert.Multiple(() =>
        {
            Assert.That(relationships, Does.Contain((MeasureId, RelationshipType.Invokes, ValueChangedId, RelationshipAttribute.None)));
            Assert.That(relationships, Does.Contain((MeasureId, RelationshipType.Invokes, FinishedId, RelationshipAttribute.None)));
            Assert.That(relationships, Does.Contain((ShowValueId, RelationshipType.Invokes, RefreshedId, RelationshipAttribute.None)));
        });
    }

    [Test]
    public void Connect_MakesTheSlotHandleTheSignal()
    {
        var relationships = Relationships(Convert());

        Assert.Multiple(() =>
        {
            // New syntax.
            Assert.That(relationships, Does.Contain((ShowValueId, RelationshipType.Handles, ValueChangedId, RelationshipAttribute.None)));
            // Old syntax: SIGNAL(finished()) / SLOT(onFinished()) carry no class, doxygen resolved them.
            Assert.That(relationships, Does.Contain((OnFinishedId, RelationshipType.Handles, FinishedId, RelationshipAttribute.None)));
            // A signal connected to a signal forwards it.
            Assert.That(relationships, Does.Contain((RefreshedId, RelationshipType.Handles, ValueChangedId, RelationshipAttribute.None)));
        });
    }

    [Test]
    public void TheConnectingFunction_UsesTheSignalWithRegistration_AndDoesNotCallTheSlot()
    {
        var relationships = Relationships(Convert());

        Assert.Multiple(() =>
        {
            Assert.That(relationships, Does.Contain((AttachId, RelationshipType.Uses, ValueChangedId, RelationshipAttribute.EventRegistration)));
            Assert.That(relationships, Does.Contain((AttachId, RelationshipType.Uses, FinishedId, RelationshipAttribute.EventRegistration)));
            Assert.That(relationships, Does.Contain((AttachId, RelationshipType.Uses, ShowValueId, RelationshipAttribute.None)));
            Assert.That(relationships, Does.Contain((AttachId, RelationshipType.Uses, OnFinishedId, RelationshipAttribute.None)));
            Assert.That(relationships.Where(r => r.Source == AttachId && r.Type is RelationshipType.Calls or RelationshipType.Invokes)
                .Select(r => r.Target), Is.EquivalentTo(new[] { PlainHelperId }), "only the lambda's call is a call");
        });
    }

    [Test]
    public void Disconnect_UsesTheSignalWithUnregistration_AndAddsNoHandler()
    {
        var relationships = Relationships(Convert());

        Assert.Multiple(() =>
        {
            Assert.That(relationships, Does.Contain((DetachId, RelationshipType.Uses, ValueChangedId, RelationshipAttribute.EventUnregistration)));
            Assert.That(relationships.Where(r => r.Source == DetachId && r.Type is RelationshipType.Calls or RelationshipType.Invokes), Is.Empty);
        });
    }

    [Test]
    public void WithoutTheSource_SignalReferencesStayPlainUses()
    {
        File.Delete(_sourceFile);
        var relationships = Relationships(Convert());

        Assert.Multiple(() =>
        {
            Assert.That(relationships, Does.Contain((MeasureId, RelationshipType.Uses, ValueChangedId, RelationshipAttribute.None)));
            Assert.That(relationships, Does.Contain((AttachId, RelationshipType.Calls, ShowValueId, RelationshipAttribute.None)), "the old rule");
            Assert.That(relationships.Where(r => r.Type is RelationshipType.Handles or RelationshipType.Invokes), Is.Empty);
        });
    }

    private static List<(string Source, RelationshipType Type, string Target, RelationshipAttribute Attributes)> Relationships(
        CSharpCodeAnalyst.CodeGraph.Graph.CodeGraph graph)
    {
        return graph.GetAllRelationships().Select(r => (r.SourceId, r.Type, r.TargetId, r.Attributes)).ToList();
    }

    private CSharpCodeAnalyst.CodeGraph.Graph.CodeGraph Convert()
    {
        var header = Path.Combine(_root, "src", "sensor.h").Replace('\\', '/');
        var cpp = _sourceFile.Replace('\\', '/');

        string Body(int start, int end)
        {
            return $"""<location file="{header}" line="1" column="1" bodyfile="{cpp}" bodystart="{start}" bodyend="{end}"/>""";
        }

        string Declaration(int line)
        {
            return $"""<location file="{header}" line="{line}" column="1"/>""";
        }

        string Refs(params string[] ids)
        {
            return string.Concat(ids.Select(id => $"""<references refid="{id}">{id}</references>"""));
        }

        WriteXml("index.xml", """
            <doxygenindex version="1.9.8">
              <compound refid="namespacedemo" kind="namespace"><name>demo</name></compound>
              <compound refid="classdemo_1_1Sensor" kind="class"><name>demo::Sensor</name></compound>
              <compound refid="classdemo_1_1Display" kind="class"><name>demo::Display</name></compound>
            </doxygenindex>
            """);

        WriteXml("namespacedemo.xml", """
            <doxygen><compounddef id="namespacedemo" kind="namespace" language="C++"><compoundname>demo</compoundname></compounddef></doxygen>
            """);

        WriteXml("classdemo_1_1Sensor.xml", $"""
            <doxygen>
              <compounddef id="classdemo_1_1Sensor" kind="class" language="C++">
                <compoundname>demo::Sensor</compoundname>
                <sectiondef kind="public-func">
                  <memberdef kind="function" id="{MeasureId}"><type>void</type><name>measure</name>{Body(7, 12)}{Refs(FinishedId, ValueChangedId)}</memberdef>
                </sectiondef>
                <sectiondef kind="signal">
                  <memberdef kind="signal" id="{ValueChangedId}"><type>void</type><name>valueChanged</name>{Declaration(14)}</memberdef>
                  <memberdef kind="signal" id="{FinishedId}"><type>void</type><name>finished</name>{Declaration(15)}</memberdef>
                </sectiondef>
                <sectiondef kind="public-slot">
                  <memberdef kind="slot" id="{ResetId}"><type>void</type><name>reset</name>{Body(14, 17)}</memberdef>
                </sectiondef>
                {Declaration(6)}
              </compounddef>
            </doxygen>
            """);

        WriteXml("classdemo_1_1Display.xml", $"""
            <doxygen>
              <compounddef id="classdemo_1_1Display" kind="class" language="C++">
                <compoundname>demo::Display</compoundname>
                <sectiondef kind="public-func">
                  <memberdef kind="function" id="{AttachId}"><type>void</type><name>attach</name>{Body(21, 31)}{Refs(FinishedId, OnFinishedId, PlainHelperId, ShowValueId, ValueChangedId, RefreshedId)}</memberdef>
                  <memberdef kind="function" id="{DetachId}"><type>void</type><name>detach</name>{Body(33, 36)}{Refs(ShowValueId, ValueChangedId)}</memberdef>
                </sectiondef>
                <sectiondef kind="public-slot">
                  <memberdef kind="slot" id="{ShowValueId}"><type>void</type><name>showValue</name>{Body(38, 42)}{Refs(PlainHelperId, RefreshedId)}</memberdef>
                </sectiondef>
                <sectiondef kind="private-slot">
                  <memberdef kind="slot" id="{OnFinishedId}"><type>void</type><name>onFinished</name>{Body(44, 46)}</memberdef>
                </sectiondef>
                <sectiondef kind="signal">
                  <memberdef kind="signal" id="{RefreshedId}"><type>void</type><name>refreshed</name>{Declaration(40)}</memberdef>
                </sectiondef>
                <sectiondef kind="private-func">
                  <memberdef kind="function" id="{PlainHelperId}"><type>void</type><name>plainHelper</name>{Body(48, 51)}</memberdef>
                </sectiondef>
                {Declaration(25)}
              </compounddef>
            </doxygen>
            """);

        return new DoxygenXmlConverter().Convert(_xmlDirectory, "QtDemo");
    }

    private void WriteXml(string fileName, string content)
    {
        File.WriteAllText(Path.Combine(_xmlDirectory, fileName), content);
    }
}

/// <summary>The textual part on its own: what counts as a call, a connect, a slot.</summary>
[TestFixture]
public class QtSignalSlotScannerTests
{
    [Test]
    public void CommentsAndStringLiterals_AreIgnored()
    {
        var facts = QtSignalSlotScanner.Scan("""
            // connect(a, &A::sig, b, &B::slot);
            /* emit gone(); */
            qDebug() << "connect(x, &X::y, z, &Z::w) and emit fake()";
            """);

        Assert.Multiple(() =>
        {
            Assert.That(facts.Connections, Is.Empty);
            Assert.That(facts.CalledNames, Does.Not.Contain("gone"));
            Assert.That(facts.CalledNames, Does.Not.Contain("fake"));
        });
    }

    [Test]
    public void TheSignatureInsideSignalAndSlotMacros_IsNoCall()
    {
        var facts = QtSignalSlotScanner.Scan("connect(a, SIGNAL(done(int)), this, SLOT(onDone(int)));");

        Assert.Multiple(() =>
        {
            Assert.That(facts.CalledNames, Does.Not.Contain("done"));
            Assert.That(facts.CalledNames, Does.Not.Contain("onDone"));
            Assert.That(facts.Connections.Single().Tokens.Select(t => (t.Name, t.Kind)), Is.EqualTo(new[]
            {
                ("done", QtSignalSlotScanner.TokenKind.SignalMacro),
                ("onDone", QtSignalSlotScanner.TokenKind.SlotMacro)
            }));
        });
    }

    [Test]
    public void AConnectSpanningLines_WithAnOverloadWrapper_IsRead()
    {
        var facts = QtSignalSlotScanner.Scan("""
            connect(spinBox,
                    qOverload<int>(&QSpinBox::valueChanged),
                    this, &ns::Panel<T>::apply);
            """);

        var tokens = facts.Connections.Single().Tokens;
        Assert.Multiple(() =>
        {
            Assert.That(tokens.Select(t => t.Name), Is.EqualTo(new[] { "valueChanged", "apply" }));
            Assert.That(tokens.Select(t => t.Qualifier), Is.EqualTo(new[] { "QSpinBox", "Panel" }));
        });
    }

    [Test]
    public void ALambdaSlot_IsMarked_AndItsBodyIsNotATokenSource()
    {
        var facts = QtSignalSlotScanner.Scan("connect(a, &A::sig, this, [this]() { other->connect(x, &X::y, z, &Z::w); helper(); });");

        var outer = facts.Connections.First();
        Assert.Multiple(() =>
        {
            Assert.That(outer.HasInlineSlot, Is.True);
            Assert.That(outer.Tokens.Select(t => t.Name), Is.EqualTo(new[] { "sig" }));
            Assert.That(facts.Connections, Has.Count.EqualTo(2), "the nested connect is a connection of its own");
            Assert.That(facts.CalledNames, Does.Contain("helper"));
        });
    }

    [Test]
    public void Disconnect_IsRecognized_ButReconnectIsNot()
    {
        var facts = QtSignalSlotScanner.Scan("disconnect(a, &A::sig, b, &B::slot); reconnect(a);");

        Assert.Multiple(() =>
        {
            Assert.That(facts.Connections.Single().IsDisconnect, Is.True);
            Assert.That(facts.CalledNames, Does.Contain("reconnect"));
        });
    }

    [Test]
    public void EmitAndPlainCall_AreBothCalls()
    {
        var facts = QtSignalSlotScanner.Scan("emit changed(1); Q_EMIT moved(); finished();");

        Assert.That(facts.CalledNames, Is.SupersetOf(new[] { "changed", "moved", "finished" }));
    }
}
