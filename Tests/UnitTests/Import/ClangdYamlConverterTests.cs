using CSharpCodeAnalyst.CodeGraph.Algorithms.Cycles;
using CSharpCodeAnalyst.CodeGraph.Algorithms.Metrics;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Importers.Clangd;

namespace CodeParserTests.UnitTests.Import;

[TestFixture]
public class ClangdYamlConverterTests
{
    private string _tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "ClangdYamlConverterTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, true);
        }
    }

    private string WriteYaml(string fileName, string content)
    {
        var path = Path.Combine(_tempDir, fileName);
        File.WriteAllText(path, content);
        return path;
    }

    private static CodeElement FindByName(CodeGraph graph, string name, CodeElementType? type = null)
    {
        return graph.Nodes.Values.Single(e => e.Name == name && (type is null || e.ElementType == type));
    }

    private static bool HasRelationship(CodeGraph graph, string sourceId, string targetId, RelationshipType type)
    {
        return graph.Nodes[sourceId].Relationships.Any(r => r.TargetId == targetId && r.Type == type);
    }

    [Test]
    public void ConvertsSymbolsRelationsAndReferences_AndFiltersExternalHeaders()
    {
        var yaml = """
                   --- !Symbol
                   ID:              0000000000000001
                   Name:            Device
                   Scope:           'app::core::'
                   SymInfo:
                     Kind:            Class
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///repo/src/core/device.h'
                     Start:
                       Line:            9
                       Column:          6
                     End:
                       Line:            9
                       Column:          12
                   Flags:           8
                   Signature:       ''
                   TemplateSpecializationArgs: ''
                   ...
                   --- !Symbol
                   ID:              0000000000000002
                   Name:            Read
                   Scope:           'app::core::Device::'
                   SymInfo:
                     Kind:            InstanceMethod
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///repo/src/core/device.h'
                     Start:
                       Line:            14
                       Column:          16
                     End:
                       Line:            14
                       Column:          20
                   Flags:           8
                   ...
                   --- !Symbol
                   ID:              0000000000000003
                   Name:            Sensor
                   Scope:           'app::core::'
                   SymInfo:
                     Kind:            Class
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///repo/src/core/sensor.h'
                     Start:
                       Line:            5
                       Column:          6
                     End:
                       Line:            5
                       Column:          12
                   Flags:           8
                   ...
                   --- !Symbol
                   ID:              0000000000000004
                   Name:            Read
                   Scope:           'app::core::Sensor::'
                   SymInfo:
                     Kind:            InstanceMethod
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///repo/src/core/sensor.h'
                     Start:
                       Line:            10
                       Column:          10
                     End:
                       Line:            10
                       Column:          14
                   Definition:
                     FileURI:         'file:///repo/src/core/sensor.cpp'
                     Start:
                       Line:            19
                       Column:          12
                     End:
                       Line:            19
                       Column:          16
                   Flags:           8
                   ...
                   --- !Symbol
                   ID:              0000000000000005
                   Name:            Sensor
                   Scope:           'app::core::Sensor::'
                   SymInfo:
                     Kind:            Constructor
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///repo/src/core/sensor.h'
                     Start:
                       Line:            8
                       Column:          4
                     End:
                       Line:            8
                       Column:          10
                   Flags:           8
                   ...
                   --- !Symbol
                   ID:              0000000000000006
                   Name:            '~Sensor'
                   Scope:           'app::core::Sensor::'
                   SymInfo:
                     Kind:            Destructor
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///repo/src/core/sensor.h'
                     Start:
                       Line:            9
                       Column:          4
                     End:
                       Line:            9
                       Column:          11
                   Flags:           8
                   ...
                   --- !Symbol
                   ID:              0000000000000007
                   Name:            m_offset
                   Scope:           'app::core::Sensor::'
                   SymInfo:
                     Kind:            Field
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///repo/src/core/sensor.h'
                     Start:
                       Line:            15
                       Column:          10
                     End:
                       Line:            15
                       Column:          18
                   Flags:           8
                   ...
                   --- !Symbol
                   ID:              0000000000000008
                   Name:            Run
                   Scope:           'app::'
                   SymInfo:
                     Kind:            Function
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///repo/src/main.cpp'
                     Start:
                       Line:            3
                       Column:          5
                     End:
                       Line:            3
                       Column:          8
                   Flags:           8
                   ...
                   --- !Symbol
                   ID:              0000000000000099
                   Name:            DcmHashDict
                   Scope:           ''
                   SymInfo:
                     Kind:            Class
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///repo/target/3rd_party/dcmtk/dchashdi.h'
                     Start:
                       Line:            10
                       Column:          6
                     End:
                       Line:            10
                       Column:          17
                   Flags:           8
                   ...
                   --- !Symbol
                   ID:              0000000000000100
                   Name:            MyAlias
                   Scope:           'app::'
                   SymInfo:
                     Kind:            TypeAlias
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///repo/src/main.cpp'
                     Start:
                       Line:            1
                       Column:          6
                     End:
                       Line:            1
                       Column:          13
                   Flags:           8
                   ...
                   --- !Refs
                   ID:              0000000000000005
                   References:
                     - Kind:            28
                       Location:
                         FileURI:         'file:///repo/src/main.cpp'
                         Start:
                           Line:            5
                           Column:          10
                         End:
                           Line:            5
                           Column:          16
                       Container:
                         ID:              0000000000000008
                     - Kind:            26
                       Location:
                         FileURI:         'file:///repo/src/core/sensor.h'
                         Start:
                           Line:            8
                           Column:          4
                         End:
                           Line:            8
                           Column:          10
                       Container:
                         ID:              0000000000000003
                   ...
                   --- !Refs
                   ID:              0000000000000004
                   References:
                     - Kind:            28
                       Location:
                         FileURI:         'file:///repo/src/main.cpp'
                         Start:
                           Line:            6
                           Column:          12
                         End:
                           Line:            6
                           Column:          16
                       Container:
                         ID:              0000000000000008
                   ...
                   --- !Refs
                   ID:              0000000000000007
                   References:
                     - Kind:            12
                       Location:
                         FileURI:         'file:///repo/src/core/sensor.cpp'
                         Start:
                           Line:            21
                           Column:          11
                         End:
                           Line:            21
                           Column:          19
                       Container:
                         ID:              0000000000000004
                     - Kind:            10
                       Location:
                         FileURI:         'file:///repo/src/core/sensor.h'
                         Start:
                           Line:            15
                           Column:          10
                         End:
                           Line:            15
                           Column:          18
                       Container:
                         ID:              0000000000000003
                   ...
                   --- !Refs
                   ID:              0000000000000001
                   References:
                     - Kind:            12
                       Location:
                         FileURI:         'file:///repo/src/core/sensor.h'
                         Start:
                           Line:            5
                           Column:          22
                         End:
                           Line:            5
                           Column:          28
                       Container:
                         ID:              0000000000000003
                   ...
                   --- !Relations
                   Subject:
                     ID:              0000000000000001
                   Predicate:       0
                   Object:
                     ID:              0000000000000003
                   ...
                   --- !Relations
                   Subject:
                     ID:              0000000000000002
                   Predicate:       1
                   Object:
                     ID:              0000000000000004
                   ...
                   """;

        var file = WriteYaml("index.yaml", yaml);
        var converter = new ClangdYamlConverter(ClangdHierarchyMode.Declared, "/repo/src");

        var graph = converter.Convert(file, "Demo");

        Assert.That(converter.SkippedExternalSymbols, Is.EqualTo(1));
        Assert.That(graph.Nodes.ContainsKey("0000000000000099"), Is.False);
        Assert.That(graph.Nodes.ContainsKey("0000000000000100"), Is.False);

        var sensor = graph.Nodes["0000000000000003"];
        var ctor = graph.Nodes["0000000000000005"];
        var dtor = graph.Nodes["0000000000000006"];
        var read = graph.Nodes["0000000000000004"];
        var field = graph.Nodes["0000000000000007"];

        Assert.That(sensor.FullName, Is.EqualTo("Demo.app.core.Sensor"));
        Assert.That(ctor.MemberRole, Is.EqualTo(MemberRole.Constructor));
        Assert.That(dtor.MemberRole, Is.EqualTo(MemberRole.Finalizer));
        Assert.That(read.MemberRole, Is.EqualTo(MemberRole.Normal));
        Assert.That(field.MemberRole, Is.EqualTo(MemberRole.Unknown));

        // 0-based clangd line/column becomes 1-based SourceLocation; both decl and def recorded.
        Assert.That(read.SourceLocations, Has.Count.EqualTo(2));
        Assert.That(read.SourceLocations[0], Is.EqualTo(new SourceLocation("/repo/src/core/sensor.h", 11, 11)));
        Assert.That(read.SourceLocations[1], Is.EqualTo(new SourceLocation("/repo/src/core/sensor.cpp", 20, 13)));

        // Relations: BaseOf -> Inherits, OverriddenBy -> Overrides
        Assert.That(HasRelationship(graph, "0000000000000003", "0000000000000001", RelationshipType.Inherits), Is.True);
        Assert.That(HasRelationship(graph, "0000000000000004", "0000000000000002", RelationshipType.Overrides), Is.True);
        // Base class ref inside derived class must not duplicate Inherits as Uses.
        Assert.That(HasRelationship(graph, "0000000000000003", "0000000000000001", RelationshipType.Uses), Is.False);

        // References: constructor produces Calls + Creates, method produces Calls, field produces Uses.
        Assert.That(HasRelationship(graph, "0000000000000008", "0000000000000005", RelationshipType.Calls), Is.True);
        Assert.That(HasRelationship(graph, "0000000000000008", "0000000000000003", RelationshipType.Creates), Is.True);
        Assert.That(HasRelationship(graph, "0000000000000008", "0000000000000004", RelationshipType.Calls), Is.True);
        Assert.That(HasRelationship(graph, "0000000000000004", "0000000000000007", RelationshipType.Uses), Is.True);

        // Pure definition refs (Kind 26 and 10) must not produce self/container Uses edges.
        Assert.That(HasRelationship(graph, "0000000000000003", "0000000000000005", RelationshipType.Calls), Is.False);
        Assert.That(HasRelationship(graph, "0000000000000003", "0000000000000007", RelationshipType.Uses), Is.False);

        // Call-site location is preserved (1-based).
        var callEdge = graph.Nodes["0000000000000008"].Relationships.Single(r => r.TargetId == "0000000000000004" && r.Type == RelationshipType.Calls);
        Assert.That(callEdge.SourceLocations, Contains.Item(new SourceLocation("/repo/src/main.cpp", 7, 13)));
    }

    [Test]
    public void EnumConstantReference_LiftsToEnclosingEnum()
    {
        var yaml = """
                   --- !Symbol
                   ID:              E1
                   Name:            Color
                   Scope:           'ui::'
                   SymInfo:
                     Kind:            Enum
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///src/color.h'
                     Start:
                       Line:            1
                       Column:          0
                   ...
                   --- !Symbol
                   ID:              E2
                   Name:            Red
                   Scope:           'ui::Color::'
                   SymInfo:
                     Kind:            EnumConstant
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///src/color.h'
                     Start:
                       Line:            2
                       Column:          4
                   ...
                   --- !Symbol
                   ID:              F1
                   Name:            Paint
                   Scope:           'ui::'
                   SymInfo:
                     Kind:            Function
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///src/paint.cpp'
                     Start:
                       Line:            5
                       Column:          0
                   ...
                   --- !Refs
                   ID:              E2
                   References:
                     - Kind:            12
                       Location:
                         FileURI:         'file:///src/paint.cpp'
                         Start:
                           Line:            7
                           Column:          10
                       Container:
                         ID:              F1
                   ...
                   """;

        var file = WriteYaml("enum.yaml", yaml);
        var graph = new ClangdYamlConverter(ClangdHierarchyMode.Declared, "/src").Convert(file, "Ui");

        Assert.That(graph.Nodes.ContainsKey("E1"), Is.True);
        Assert.That(graph.Nodes.ContainsKey("E2"), Is.False);
        Assert.That(HasRelationship(graph, "F1", "E1", RelationshipType.Uses), Is.True);
    }

    [Test]
    public void BaseConstructorCall_AddsCallsWithoutFalseCreates()
    {
        var yaml = """
                   --- !Symbol
                   ID:              B
                   Name:            Base
                   Scope:           ''
                   SymInfo:
                     Kind:            Class
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///src/base.h'
                   ...
                   --- !Symbol
                   ID:              B_CTOR
                   Name:            Base
                   Scope:           'Base::'
                   SymInfo:
                     Kind:            Constructor
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///src/base.h'
                   ...
                   --- !Symbol
                   ID:              D
                   Name:            Derived
                   Scope:           ''
                   SymInfo:
                     Kind:            Class
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///src/derived.h'
                   ...
                   --- !Symbol
                   ID:              D_CTOR
                   Name:            Derived
                   Scope:           'Derived::'
                   SymInfo:
                     Kind:            Constructor
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///src/derived.h'
                   ...
                   --- !Relations
                   Subject:
                     ID:              B
                   Predicate:       0
                   Object:
                     ID:              D
                   ...
                   --- !Refs
                   ID:              B_CTOR
                   References:
                     - Kind:            28
                       Location:
                         FileURI:         'file:///src/derived.h'
                       Container:
                         ID:              D_CTOR
                   ...
                   """;

        var file = WriteYaml("base_ctor.yaml", yaml);
        var graph = new ClangdYamlConverter(ClangdHierarchyMode.Declared, "/src").Convert(file, "App");

        Assert.That(HasRelationship(graph, "D_CTOR", "B_CTOR", RelationshipType.Calls), Is.True);
        Assert.That(HasRelationship(graph, "D_CTOR", "B", RelationshipType.Creates), Is.False);
    }

    [Test]
    public void DirectoryMode_BuildsFolderNamespacesAndKeepsNestedTypesUnderOuterType()
    {
        var yaml = """
                   --- !Symbol
                   ID:              OUTER
                   Name:            Outer
                   Scope:           'flat::'
                   SymInfo:
                     Kind:            Class
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///media/repo/src/core/widgets/outer.h'
                   ...
                   --- !Symbol
                   ID:              INNER
                   Name:            Inner
                   Scope:           'flat::Outer::'
                   SymInfo:
                     Kind:            Struct
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///media/repo/src/core/widgets/outer.h'
                   ...
                   --- !Symbol
                   ID:              METHOD
                   Name:            Work
                   Scope:           'flat::Outer::'
                   SymInfo:
                     Kind:            InstanceMethod
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///media/repo/src/core/widgets/outer.h'
                   Definition:
                     FileURI:         'file:///media/repo/src/core/widgets/outer.cpp'
                   ...
                   --- !Symbol
                   ID:              ROOT_FN
                   Name:            main
                   Scope:           ''
                   SymInfo:
                     Kind:            Function
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///media/repo/src/main.cpp'
                   ...
                   --- !Refs
                   ID:              METHOD
                   References:
                     - Kind:            28
                       Location:
                         FileURI:         'file:///media/repo/src/main.cpp'
                       Container:
                         ID:              ROOT_FN
                   ...
                   """;

        var file = WriteYaml("dirs.yaml", yaml);
        var graph = new ClangdYamlConverter(ClangdHierarchyMode.Directories, "/media/repo/src").Convert(file, "Repo");

        Assert.That(graph.Nodes["OUTER"].FullName, Is.EqualTo("Repo.core.widgets.Outer"));
        Assert.That(graph.Nodes["INNER"].FullName, Is.EqualTo("Repo.core.widgets.Outer.Inner"));
        Assert.That(graph.Nodes["METHOD"].FullName, Is.EqualTo("Repo.core.widgets.Outer.Work"));
        Assert.That(graph.Nodes["ROOT_FN"].FullName, Is.EqualTo("Repo.global._free.main"));
        Assert.That(HasRelationship(graph, "ROOT_FN", "METHOD", RelationshipType.Calls), Is.True);
    }

    [Test]
    public void MergesMultipleYamlFiles_AndDeduplicatesSharedHeaderSymbols()
    {
        var yamlA = """
                    --- !Symbol
                    ID:              SHARED
                    Name:            Logger
                    Scope:           'shared::'
                    SymInfo:
                      Kind:            Class
                      Lang:            Cpp
                    CanonicalDeclaration:
                      FileURI:         'file:///repo/src/shared/logger.h'
                    ...
                    --- !Symbol
                    ID:              LOG_FN
                    Name:            Write
                    Scope:           'shared::Logger::'
                    SymInfo:
                      Kind:            StaticMethod
                      Lang:            Cpp
                    CanonicalDeclaration:
                      FileURI:         'file:///repo/src/shared/logger.h'
                    ...
                    --- !Symbol
                    ID:              A_FN
                    Name:            RunA
                    Scope:           'a::'
                    SymInfo:
                      Kind:            Function
                      Lang:            Cpp
                    CanonicalDeclaration:
                      FileURI:         'file:///repo/src/a/a.cpp'
                    ...
                    --- !Refs
                    ID:              LOG_FN
                    References:
                      - Kind:            28
                        Location:
                          FileURI:         'file:///repo/src/a/a.cpp'
                        Container:
                          ID:              A_FN
                    ...
                    """;

        var yamlB = """
                    --- !Symbol
                    ID:              SHARED
                    Name:            Logger
                    Scope:           'shared::'
                    SymInfo:
                      Kind:            Class
                      Lang:            Cpp
                    CanonicalDeclaration:
                      FileURI:         'file:///repo/src/shared/logger.h'
                    ...
                    --- !Symbol
                    ID:              LOG_FN
                    Name:            Write
                    Scope:           'shared::Logger::'
                    SymInfo:
                      Kind:            StaticMethod
                      Lang:            Cpp
                    CanonicalDeclaration:
                      FileURI:         'file:///repo/src/shared/logger.h'
                    ...
                    --- !Symbol
                    ID:              B_FN
                    Name:            RunB
                    Scope:           'b::'
                    SymInfo:
                      Kind:            Function
                      Lang:            Cpp
                    CanonicalDeclaration:
                      FileURI:         'file:///repo/src/b/b.cpp'
                    ...
                    --- !Refs
                    ID:              LOG_FN
                    References:
                      - Kind:            28
                        Location:
                          FileURI:         'file:///repo/src/b/b.cpp'
                        Container:
                          ID:              B_FN
                    ...
                    """;

        var fileA = WriteYaml("a.yaml", yamlA);
        var fileB = WriteYaml("b.yaml", yamlB);

        var graph = new ClangdYamlConverter(ClangdHierarchyMode.Declared, "/repo/src")
            .Convert([fileA, fileB], "Merged");

        Assert.That(graph.Nodes.ContainsKey("SHARED"), Is.True);
        Assert.That(HasRelationship(graph, "A_FN", "LOG_FN", RelationshipType.Calls), Is.True);
        Assert.That(HasRelationship(graph, "B_FN", "LOG_FN", RelationshipType.Calls), Is.True);
    }

    [Test]
    public void SanitizesWhitespaceInOperatorsAndTemplates_AndHandlesWindowsUris()
    {
        var yaml = """
                   --- !Symbol
                   ID:              BOX
                   Name:            Box
                   Scope:           'app::'
                   SymInfo:
                     Kind:            Class
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///C:/Projects/Demo/src/box.h'
                     Start:
                       Line:            0
                       Column:          0
                   TemplateSpecializationArgs: '< int >'
                   ...
                   --- !Symbol
                   ID:              OP
                   Name:            'operator =='
                   Scope:           'app::Box< int >::'
                   SymInfo:
                     Kind:            InstanceMethod
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///c:/Projects/Demo/src/box.h'
                     Start:
                       Line:            2
                       Column:          4
                   ...
                   """;

        var file = WriteYaml("win.yaml", yaml);
        var graph = new ClangdYamlConverter(ClangdHierarchyMode.Declared, @"C:\Projects\Demo\src").Convert(file, "WinApp");

        var box = FindByName(graph, "Box<int>", CodeElementType.Class);
        var op = FindByName(graph, "operator==", CodeElementType.Method);

        Assert.That(op.Parent, Is.EqualTo(box));
        Assert.That(box.SourceLocations[0].File, Is.EqualTo(@"C:\Projects\Demo\src\box.h"));
    }

    [Test]
    public void FreeFunctions_ArePlacedInSyntheticFreeClass_VisibleToCycleFinderAndTypeGraph()
    {
        var yaml = """
                   --- !Symbol
                   ID:              C_WORKER
                   Name:            Worker
                   Scope:           'flux::'
                   SymInfo:
                     Kind:            Class
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///repo/src/flux/worker.h'
                   ...
                   --- !Symbol
                   ID:              M_RUN
                   Name:            Run
                   Scope:           'flux::Worker::'
                   SymInfo:
                     Kind:            InstanceMethod
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///repo/src/flux/worker.h'
                   ...
                   --- !Symbol
                   ID:              F_DISPATCH
                   Name:            DispatchAction
                   Scope:           'flux::'
                   SymInfo:
                     Kind:            Function
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///repo/src/flux/dispatch.cpp'
                   ...
                   --- !Symbol
                   ID:              C_OTHER
                   Name:            OnlyTypes
                   Scope:           'other::'
                   SymInfo:
                     Kind:            Class
                     Lang:            Cpp
                   CanonicalDeclaration:
                     FileURI:         'file:///repo/src/other/only_types.h'
                   ...
                   --- !Refs
                   ID:              F_DISPATCH
                   References:
                     - Kind:            28
                       Location:
                         FileURI:         'file:///repo/src/flux/worker.cpp'
                       Container:
                         ID:              M_RUN
                   ...
                   --- !Refs
                   ID:              M_RUN
                   References:
                     - Kind:            28
                       Location:
                         FileURI:         'file:///repo/src/flux/dispatch.cpp'
                       Container:
                         ID:              F_DISPATCH
                   ...
                   """;

        var file = WriteYaml("free.yaml", yaml);
        var graph = new ClangdYamlConverter(ClangdHierarchyMode.Declared, "/repo/src").Convert(file, "App");

        var dispatch = graph.Nodes["F_DISPATCH"];
        var freeClass = dispatch.Parent;
        Assert.That(freeClass, Is.Not.Null);
        Assert.That(freeClass!.ElementType, Is.EqualTo(CodeElementType.Class));
        Assert.That(freeClass.Name, Is.EqualTo(ClangdYamlConverter.FreeFunctionsClassName));
        Assert.That(freeClass.FullName, Is.EqualTo("App.flux._free"));
        Assert.That(dispatch.FullName, Is.EqualTo("App.flux._free.DispatchAction"));

        // Namespaces with only real types must not receive an empty "_free" class.
        Assert.That(graph.Nodes.Values.Count(n => n.Name == ClangdYamlConverter.FreeFunctionsClassName), Is.EqualTo(1));

        // Same-namespace cycle between a free function and a class is detected at type level.
        var cycles = CycleFinder.FindCycleGroups(graph);
        Assert.That(cycles, Has.Count.EqualTo(1));
        Assert.That(cycles[0].CodeGraph.Nodes.ContainsKey("C_WORKER"), Is.True);
        Assert.That(cycles[0].CodeGraph.Nodes.ContainsKey(freeClass.Id), Is.True);

        // TypeGraph (DSM / system metrics) includes the synthetic "_free" class and both edges.
        var typeGraph = TypeGraph.Build(graph);
        Assert.That(typeGraph.Vertices, Contains.Item(freeClass.Id));
        Assert.That(typeGraph.Out["C_WORKER"], Contains.Item(freeClass.Id));
        Assert.That(typeGraph.Out[freeClass.Id], Contains.Item("C_WORKER"));
    }
}
