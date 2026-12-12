using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Importers.Clangd;
using CSharpCodeAnalyst.Importers.Clangd.Qt;

namespace CodeParserTests.UnitTests.Import;

[TestFixture]
public class ClangdQtSignalSlotTests
{
    private string _root = null!;
    private string _srcDir = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "ClangdQtSignalSlotTests_" + Guid.NewGuid().ToString("N"));
        _srcDir = Path.Combine(_root, "src");
        Directory.CreateDirectory(_srcDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private string WriteSource(string relativeName, string content)
    {
        var path = Path.Combine(_srcDir, relativeName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private static string ToFileUri(string path)
    {
        var normalized = path.Replace('\\', '/');
        return normalized.StartsWith('/') ? "file://" + normalized : "file:///" + normalized;
    }

    private static (int Line, int Col) FindPosition(string source, string marker, int occurrence = 0)
    {
        var index = -1;
        var searchFrom = 0;
        for (var i = 0; i <= occurrence; i++)
        {
            index = source.IndexOf(marker, searchFrom, StringComparison.Ordinal);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), $"Marker '{marker}' (occurrence {i}) not found.");
            searchFrom = index + marker.Length;
        }

        var line = 0;
        var lastNewline = -1;
        for (var i = 0; i < index; i++)
        {
            if (source[i] == '\n')
            {
                line++;
                lastNewline = i;
            }
        }

        return (line, index - lastNewline - 1);
    }

    private static Relationship? FindRelationship(CodeGraph graph, string sourceId, string targetId, RelationshipType type)
    {
        return graph.Nodes[sourceId].Relationships.SingleOrDefault(r => r.TargetId == targetId && r.Type == type);
    }

    [Test]
    public void FindSignalLines_RespectsAccessSectionsNestedTypesAndComments()
    {
        var header = """
                     class Sensor : public QObject {
                         Q_OBJECT
                     public:
                         void measure();
                         // signals: not a real section
                     signals:
                         void valueChanged(int value);
                         struct Helper {
                             void notASignal();
                         };
                         void finished();
                     public slots:
                         void reset();
                     Q_SIGNALS:
                         void qmlOnly();
                     private:
                         void helper();
                         Q_SIGNAL
                         void annotatedSignal();
                         void afterAnnotated();
                     };
                     """;

        var lines = QtSignalSections.FindSignalLines(header);

        Assert.Multiple(() =>
        {
            Assert.That(lines, Does.Not.Contain(FindPosition(header, "measure").Line));
            Assert.That(lines, Contains.Item(FindPosition(header, "valueChanged").Line));
            Assert.That(lines, Does.Not.Contain(FindPosition(header, "notASignal").Line));
            Assert.That(lines, Contains.Item(FindPosition(header, "finished").Line));
            Assert.That(lines, Does.Not.Contain(FindPosition(header, "reset").Line));
            Assert.That(lines, Contains.Item(FindPosition(header, "qmlOnly").Line));
            Assert.That(lines, Does.Not.Contain(FindPosition(header, "helper").Line));
            Assert.That(lines, Contains.Item(FindPosition(header, "annotatedSignal").Line));
            Assert.That(lines, Does.Not.Contain(FindPosition(header, "afterAnnotated").Line));
        });
    }

    [Test]
    public void ConnectsEmitsForwardsLambdasGettersAndDisconnects_AreModelledLikeCSharpEvents()
    {
        var headerText = """
                         class Sensor : public QObject {
                         public:
                             void measure();
                         signals:
                             void valueChanged(int v);
                             void qmlOnly();
                         };

                         class Display : public QObject {
                         public:
                             Sensor* getSensor();
                             Display* getDisplay();
                             void wire();
                             void unwire();
                             void helper();
                         public slots:
                             void showValue(int v);
                             void onDestroyed();
                             void bothConnectedAndCalled();
                         signals:
                             void refreshed();
                         };
                         """;

        var cppText = """
                      void Sensor::measure() {
                          emit valueChanged(42);
                          emit qmlOnly();
                      }

                      void Display::wire() {
                          connect(getSensor(), &Sensor::valueChanged,
                                  getDisplay(), &Display::showValue);
                          connect(getSensor(), &Sensor::valueChanged,
                                  this, &Display::refreshed);
                          connect(getSensor(), &Sensor::valueChanged,
                                  this, [this]() { helper(); });
                          connect(getSensor(), &QObject::destroyed,
                                  this, &Display::onDestroyed);
                          connect(getSensor(), &Sensor::valueChanged,
                                  this, &Display::bothConnectedAndCalled);
                          bothConnectedAndCalled();
                      }

                      void Display::unwire() {
                          disconnect(getSensor(), &Sensor::valueChanged,
                                     this, &Display::showValue);
                      }
                      """;

        var headerPath = WriteSource("sensor.h", headerText);
        var cppPath = WriteSource("sensor.cpp", cppText);
        var headerUri = ToFileUri(headerPath);
        var cppUri = ToFileUri(cppPath);

        // Positions in header (0-based, matching clangd).
        var hMeasure = FindPosition(headerText, "measure");
        var hValueChanged = FindPosition(headerText, "valueChanged");
        var hQmlOnly = FindPosition(headerText, "qmlOnly");
        var hGetSensor = FindPosition(headerText, "getSensor");
        var hGetDisplay = FindPosition(headerText, "getDisplay");
        var hWire = FindPosition(headerText, "wire");
        var hUnwire = FindPosition(headerText, "unwire");
        var hHelper = FindPosition(headerText, "helper");
        var hShowValue = FindPosition(headerText, "showValue");
        var hOnDestroyed = FindPosition(headerText, "onDestroyed");
        var hBoth = FindPosition(headerText, "bothConnectedAndCalled");
        var hRefreshed = FindPosition(headerText, "refreshed");

        // Positions in cpp (0-based).
        var emitValueChanged = FindPosition(cppText, "valueChanged", 0);
        var emitQmlOnly = FindPosition(cppText, "qmlOnly", 0);

        var connect0 = FindPosition(cppText, "connect(", 0);
        var connect1 = FindPosition(cppText, "connect(", 1);
        var connect2 = FindPosition(cppText, "connect(", 2);
        var connect3 = FindPosition(cppText, "connect(", 3);
        var connect4 = FindPosition(cppText, "connect(", 4);
        var disconnect0 = FindPosition(cppText, "disconnect(", 0);

        var getSensor0 = FindPosition(cppText, "getSensor", 0);
        var getDisplay0 = FindPosition(cppText, "getDisplay", 0);
        var sigInConnect0 = FindPosition(cppText, "valueChanged", 1);
        var slotShowValue0 = FindPosition(cppText, "showValue", 0);
        var sigInConnect1 = FindPosition(cppText, "valueChanged", 2);
        var slotRefreshed = FindPosition(cppText, "refreshed", 0);
        var sigInConnect2 = FindPosition(cppText, "valueChanged", 3);
        var helperInLambda = FindPosition(cppText, "helper", 0);
        var slotOnDestroyed = FindPosition(cppText, "onDestroyed", 0);
        var sigInConnect4 = FindPosition(cppText, "valueChanged", 4);
        var slotBothInConnect = FindPosition(cppText, "bothConnectedAndCalled", 0);
        var directBothCall = FindPosition(cppText, "bothConnectedAndCalled", 1);
        var sigInDisconnect = FindPosition(cppText, "valueChanged", 5);
        var slotInDisconnect = FindPosition(cppText, "showValue", 1);

        var yaml = $"""
                    --- !Symbol
                    ID:              QT_CONNECT_1
                    Name:            connect
                    Scope:           'QObject::'
                    SymInfo:
                      Kind:            StaticMethod
                      Lang:            Cpp
                    CanonicalDeclaration:
                      FileURI:         'file:///usr/include/qt6/QtCore/qobject.h'
                      Start:
                        Line:            209
                        Column:          35
                    ...
                    --- !Symbol
                    ID:              QT_CONNECT_2
                    Name:            connect
                    Scope:           'QObject::'
                    SymInfo:
                      Kind:            StaticMethod
                      Lang:            Cpp
                    CanonicalDeclaration:
                      FileURI:         'file:///usr/include/qt6/QtCore/qobject.h'
                      Start:
                        Line:            220
                        Column:          35
                    ...
                    --- !Symbol
                    ID:              QT_DISCONNECT
                    Name:            disconnect
                    Scope:           'QObject::'
                    SymInfo:
                      Kind:            StaticMethod
                      Lang:            Cpp
                    CanonicalDeclaration:
                      FileURI:         'file:///usr/include/qt6/QtCore/qobject.h'
                      Start:
                        Line:            300
                        Column:          35
                    ...
                    {Symbol("C_SENSOR", "Sensor", "", "Class", headerUri, 0, 6)}
                    {Symbol("M_MEASURE", "measure", "Sensor::", "InstanceMethod", headerUri, hMeasure.Line, hMeasure.Col)}
                    {Symbol("S_VALUE_CHANGED", "valueChanged", "Sensor::", "InstanceMethod", headerUri, hValueChanged.Line, hValueChanged.Col)}
                    {Symbol("S_QML_ONLY", "qmlOnly", "Sensor::", "InstanceMethod", headerUri, hQmlOnly.Line, hQmlOnly.Col)}
                    {Symbol("C_DISPLAY", "Display", "", "Class", headerUri, 8, 6)}
                    {Symbol("M_GET_SENSOR", "getSensor", "Display::", "InstanceMethod", headerUri, hGetSensor.Line, hGetSensor.Col)}
                    {Symbol("M_GET_DISPLAY", "getDisplay", "Display::", "InstanceMethod", headerUri, hGetDisplay.Line, hGetDisplay.Col)}
                    {Symbol("M_WIRE", "wire", "Display::", "InstanceMethod", headerUri, hWire.Line, hWire.Col)}
                    {Symbol("M_UNWIRE", "unwire", "Display::", "InstanceMethod", headerUri, hUnwire.Line, hUnwire.Col)}
                    {Symbol("M_HELPER", "helper", "Display::", "InstanceMethod", headerUri, hHelper.Line, hHelper.Col)}
                    {Symbol("M_SHOW_VALUE", "showValue", "Display::", "InstanceMethod", headerUri, hShowValue.Line, hShowValue.Col)}
                    {Symbol("M_ON_DESTROYED", "onDestroyed", "Display::", "InstanceMethod", headerUri, hOnDestroyed.Line, hOnDestroyed.Col)}
                    {Symbol("M_BOTH", "bothConnectedAndCalled", "Display::", "InstanceMethod", headerUri, hBoth.Line, hBoth.Col)}
                    {Symbol("S_REFRESHED", "refreshed", "Display::", "InstanceMethod", headerUri, hRefreshed.Line, hRefreshed.Col)}
                    --- !Refs
                    ID:              QT_CONNECT_1
                    References:
                    {RefItem(28, cppUri, connect0, "M_WIRE")}
                    {RefItem(28, cppUri, connect1, "M_WIRE")}
                    {RefItem(28, cppUri, connect2, "M_WIRE")}
                    {RefItem(28, cppUri, connect3, "M_WIRE")}
                    {RefItem(28, cppUri, connect4, "M_WIRE")}
                    ...
                    --- !Refs
                    ID:              QT_CONNECT_2
                    References:
                    {RefItem(28, cppUri, connect3, "M_WIRE")}
                    ...
                    --- !Refs
                    ID:              QT_DISCONNECT
                    References:
                    {RefItem(28, cppUri, disconnect0, "M_UNWIRE")}
                    ...
                    --- !Refs
                    ID:              S_VALUE_CHANGED
                    References:
                    {RefItem(28, cppUri, emitValueChanged, "M_MEASURE")}
                    {RefItem(28, cppUri, sigInConnect0, "M_WIRE")}
                    {RefItem(28, cppUri, sigInConnect1, "M_WIRE")}
                    {RefItem(28, cppUri, sigInConnect2, "M_WIRE")}
                    {RefItem(28, cppUri, sigInConnect4, "M_WIRE")}
                    {RefItem(28, cppUri, sigInDisconnect, "M_UNWIRE")}
                    ...
                    --- !Refs
                    ID:              S_QML_ONLY
                    References:
                    {RefItem(28, cppUri, emitQmlOnly, "M_MEASURE")}
                    ...
                    --- !Refs
                    ID:              M_GET_SENSOR
                    References:
                    {RefItem(28, cppUri, getSensor0, "M_WIRE")}
                    ...
                    --- !Refs
                    ID:              M_GET_DISPLAY
                    References:
                    {RefItem(28, cppUri, getDisplay0, "M_WIRE")}
                    ...
                    --- !Refs
                    ID:              M_SHOW_VALUE
                    References:
                    {RefItem(28, cppUri, slotShowValue0, "M_WIRE")}
                    {RefItem(28, cppUri, slotInDisconnect, "M_UNWIRE")}
                    ...
                    --- !Refs
                    ID:              S_REFRESHED
                    References:
                    {RefItem(28, cppUri, slotRefreshed, "M_WIRE")}
                    ...
                    --- !Refs
                    ID:              M_HELPER
                    References:
                    {RefItem(28, cppUri, helperInLambda, "M_WIRE")}
                    ...
                    --- !Refs
                    ID:              M_ON_DESTROYED
                    References:
                    {RefItem(28, cppUri, slotOnDestroyed, "M_WIRE")}
                    ...
                    --- !Refs
                    ID:              M_BOTH
                    References:
                    {RefItem(28, cppUri, slotBothInConnect, "M_WIRE")}
                    {RefItem(28, cppUri, directBothCall, "M_WIRE")}
                    ...
                    """;

        var yamlPath = Path.Combine(_root, "index.yaml");
        File.WriteAllText(yamlPath, yaml);

        var graph = new ClangdYamlConverter(ClangdHierarchyMode.Declared, _srcDir).Convert(yamlPath, "QtDemo");

        Assert.Multiple(() =>
        {
            // Signals become Event (including qmlOnly with no C++ connect); slots remain Method.
            Assert.That(graph.Nodes["S_VALUE_CHANGED"].ElementType, Is.EqualTo(CodeElementType.Event));
            Assert.That(graph.Nodes["S_QML_ONLY"].ElementType, Is.EqualTo(CodeElementType.Event));
            Assert.That(graph.Nodes["S_REFRESHED"].ElementType, Is.EqualTo(CodeElementType.Event));
            Assert.That(graph.Nodes["M_SHOW_VALUE"].ElementType, Is.EqualTo(CodeElementType.Method));
            Assert.That(graph.Nodes["M_ON_DESTROYED"].ElementType, Is.EqualTo(CodeElementType.Method));

            // emit -> Invokes (no Calls).
            Assert.That(FindRelationship(graph, "M_MEASURE", "S_VALUE_CHANGED", RelationshipType.Invokes), Is.Not.Null);
            Assert.That(FindRelationship(graph, "M_MEASURE", "S_VALUE_CHANGED", RelationshipType.Calls), Is.Null);
            Assert.That(FindRelationship(graph, "M_MEASURE", "S_QML_ONLY", RelationshipType.Invokes), Is.Not.Null);

            // connect(getSensor(), &Sensor::valueChanged, getDisplay(), &Display::showValue)
            var regEdge = FindRelationship(graph, "M_WIRE", "S_VALUE_CHANGED", RelationshipType.Uses);
            Assert.That(regEdge, Is.Not.Null);
            Assert.That(regEdge!.Attributes, Is.EqualTo(RelationshipAttribute.EventRegistration));
            Assert.That(FindRelationship(graph, "M_WIRE", "S_VALUE_CHANGED", RelationshipType.Invokes), Is.Null);

            Assert.That(FindRelationship(graph, "M_WIRE", "M_SHOW_VALUE", RelationshipType.Uses), Is.Not.Null);
            Assert.That(FindRelationship(graph, "M_WIRE", "M_SHOW_VALUE", RelationshipType.Calls), Is.Null);

            var handlesEdge = FindRelationship(graph, "M_SHOW_VALUE", "S_VALUE_CHANGED", RelationshipType.Handles);
            Assert.That(handlesEdge, Is.Not.Null);
            Assert.That(handlesEdge!.Attributes, Is.EqualTo(RelationshipAttribute.None));

            // Getters inside connect(...) stay Calls.
            Assert.That(FindRelationship(graph, "M_WIRE", "M_GET_SENSOR", RelationshipType.Calls), Is.Not.Null);
            Assert.That(FindRelationship(graph, "M_WIRE", "M_GET_DISPLAY", RelationshipType.Calls), Is.Not.Null);

            // Signal-to-signal forwarding: refreshed Handles valueChanged, wire Uses refreshed (not Invokes).
            Assert.That(FindRelationship(graph, "S_REFRESHED", "S_VALUE_CHANGED", RelationshipType.Handles), Is.Not.Null);
            Assert.That(FindRelationship(graph, "M_WIRE", "S_REFRESHED", RelationshipType.Uses), Is.Not.Null);
            Assert.That(FindRelationship(graph, "M_WIRE", "S_REFRESHED", RelationshipType.Invokes), Is.Null);

            // Lambda slot: helper() inside lambda stays Calls, not Handles.
            Assert.That(FindRelationship(graph, "M_WIRE", "M_HELPER", RelationshipType.Calls), Is.Not.Null);
            Assert.That(FindRelationship(graph, "M_HELPER", "S_VALUE_CHANGED", RelationshipType.Handles), Is.Null);

            // External Qt signal (&QObject::destroyed -> &Display::onDestroyed): no false Calls, not upgraded to Event.
            Assert.That(FindRelationship(graph, "M_WIRE", "M_ON_DESTROYED", RelationshipType.Uses), Is.Not.Null);
            Assert.That(FindRelationship(graph, "M_WIRE", "M_ON_DESTROYED", RelationshipType.Calls), Is.Null);

            // Both connected and directly called: keeps Uses at connect site AND Calls at call site.
            Assert.That(FindRelationship(graph, "M_WIRE", "M_BOTH", RelationshipType.Uses), Is.Not.Null);
            Assert.That(FindRelationship(graph, "M_WIRE", "M_BOTH", RelationshipType.Calls), Is.Not.Null);
            Assert.That(FindRelationship(graph, "M_BOTH", "S_VALUE_CHANGED", RelationshipType.Handles), Is.Not.Null);

            // disconnect: EventUnregistration, Uses slot, no Calls.
            var unregEdge = FindRelationship(graph, "M_UNWIRE", "S_VALUE_CHANGED", RelationshipType.Uses);
            Assert.That(unregEdge, Is.Not.Null);
            Assert.That(unregEdge!.Attributes, Is.EqualTo(RelationshipAttribute.EventUnregistration));
            Assert.That(FindRelationship(graph, "M_UNWIRE", "M_SHOW_VALUE", RelationshipType.Uses), Is.Not.Null);
            Assert.That(FindRelationship(graph, "M_UNWIRE", "M_SHOW_VALUE", RelationshipType.Calls), Is.Null);
        });
    }

    [Test]
    public void MissingSourceFiles_DegradesGracefullyWithoutThrowing()
    {
        var yaml = """
                   --- !Symbol
                   ID:              QT_CONNECT
                   Name:            connect
                   Scope:           'QObject::'
                   SymInfo:
                     Kind:            StaticMethod
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///usr/include/qt6/QtCore/qobject.h'
                   ...
                   --- !Symbol
                   ID:              C_A
                   Name:            A
                   Scope:           ''
                   SymInfo:
                     Kind:            Class
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///nonexistent/src/a.h'
                   ...
                   --- !Symbol
                   ID:              M_WIRE
                   Name:            wire
                   Scope:           'A::'
                   SymInfo:
                     Kind:            InstanceMethod
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///nonexistent/src/a.h'
                   ...
                   --- !Symbol
                   ID:              M_SLOT
                   Name:            onTick
                   Scope:           'A::'
                   SymInfo:
                     Kind:            InstanceMethod
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///nonexistent/src/a.h'
                   ...
                   --- !Refs
                   ID:              QT_CONNECT
                   References:
                     - Kind:            28
                       Location:
                         FileURI:         'file:///nonexistent/src/a.cpp'
                         Start:
                           Line:            5
                           Column:          4
                       Container:
                         ID:              M_WIRE
                   ...
                   --- !Refs
                   ID:              M_SLOT
                   References:
                     - Kind:            28
                       Location:
                         FileURI:         'file:///nonexistent/src/a.cpp'
                         Start:
                           Line:            5
                           Column:          40
                       Container:
                         ID:              M_WIRE
                   ...
                   """;

        var yamlPath = Path.Combine(_root, "missing_sources.yaml");
        File.WriteAllText(yamlPath, yaml);

        var graph = new ClangdYamlConverter(ClangdHierarchyMode.Declared, "/nonexistent/src").Convert(yamlPath, "Remote");

        Assert.That(graph.Nodes["M_SLOT"].ElementType, Is.EqualTo(CodeElementType.Method));
        Assert.That(FindRelationship(graph, "M_WIRE", "M_SLOT", RelationshipType.Calls), Is.Not.Null);
    }

    private static string Symbol(string id, string name, string scope, string kind, string fileUri, int line, int col)
    {
        return $"""
                --- !Symbol
                ID:              {id}
                Name:            {name}
                Scope:           '{scope}'
                SymInfo:
                  Kind:            {kind}
                  Lang:            Cpp
                CanonicalDeclaration:
                  FileURI:         '{fileUri}'
                  Start:
                    Line:            {line}
                    Column:          {col}
                ...
                """;
    }

    private static string RefItem(int kind, string fileUri, (int Line, int Col) pos, string containerId)
    {
        return $"""
                  - Kind:            {kind}
                    Location:
                      FileURI:         '{fileUri}'
                      Start:
                        Line:            {pos.Line}
                        Column:          {pos.Col}
                    Container:
                      ID:              {containerId}
                """;
    }
}
