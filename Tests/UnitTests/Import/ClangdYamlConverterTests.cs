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
        // enum class Color { Red }: only a scoped enum appears in its enumerators' Scope. No definition
        // reference here, so the Scope is all the converter has. Unscoped enums: see
        // UnscopedEnumConstant_LiftsToTheEnumNamedByItsDefinitionReference.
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

    // Shape of the following documents verified against real clangd-indexer output.

    private static string Symbol(string id, string name, string scope, string kind, string file, int line,
        string? definitionFile = null, string templateArgs = "")
    {
        var definition = definitionFile is null
            ? string.Empty
            : $"Definition:\n  FileURI:         'file://{definitionFile}'\n  Start:\n    Line:            {line}\n    Column:          0\n";
        return $"--- !Symbol\nID:              {id}\nName:            '{name}'\nScope:           '{scope}'\n" +
               $"SymInfo:\n  Kind:            {kind}\n  Lang:            Cpp\n" +
               $"CanonicalDeclaration:\n  FileURI:         'file://{file}'\n  Start:\n    Line:            {line}\n    Column:          0\n" +
               definition +
               $"TemplateSpecializationArgs: '{templateArgs}'\n...\n";
    }

    private static string Refs(string targetId, params (int Kind, string File, int Line, string ContainerId)[] references)
    {
        var text = $"--- !Refs\nID:              {targetId}\nReferences:\n";
        foreach (var (kind, file, line, containerId) in references)
        {
            text += $"  - Kind:            {kind}\n    Location:\n      FileURI:         'file://{file}'\n" +
                    $"      Start:\n        Line:            {line}\n        Column:          4\n" +
                    $"    Container:\n      ID:              {containerId}\n";
        }

        return text + "...\n";
    }

    /// <summary>clangd's "Subject BaseOf Object": <paramref name="derivedId" /> inherits <paramref name="baseId" />.</summary>
    private static string BaseOf(string baseId, string derivedId)
    {
        return $"--- !Relations\nSubject:\n  ID:              {baseId}\nPredicate:       0\nObject:\n  ID:              {derivedId}\n...\n";
    }

    [Test]
    public void UnscopedEnumConstant_LiftsToTheEnumNamedByItsDefinitionReference()
    {
        // enum Color { Red }; in namespace ui. Clang leaves an unscoped enum out of its enumerators'
        // qualified names, so Red's Scope is 'ui::' (not 'ui::Color::'). Only the definition reference
        // (Kind 10 = Definition | Spelled) names the Enum, as its Container - and here it comes after the usage.
        var yaml = Symbol("E1", "Color", "ui::", "Enum", "/src/color.h", 1) +
                   Symbol("E2", "Red", "ui::", "EnumConstant", "/src/color.h", 2) +
                   Symbol("F1", "Paint", "ui::", "Function", "/src/paint.cpp", 5) +
                   Refs("E2", (12, "/src/paint.cpp", 7, "F1"), (10, "/src/color.h", 2, "E1"));

        var converter = new ClangdYamlConverter(ClangdHierarchyMode.Declared, "/src");
        var graph = converter.Convert(WriteYaml("unscoped.yaml", yaml), "Ui");

        Assert.That(HasRelationship(graph, "F1", "E1", RelationshipType.Uses), Is.True);
        Assert.That(graph.Nodes.ContainsKey("E2"), Is.False);
        Assert.That(converter.SkippedUnresolvedReferences, Is.Zero);
    }

    [Test]
    public void AnonymousEnumConstantInClass_LiftsToTheEnclosingClass()
    {
        // class Widget { enum { MaxItems = 8 }; }; The anonymous enum is no symbol, so the definition
        // reference's Container is the class itself.
        var yaml = Symbol("C1", "Widget", "", "Class", "/src/widget.h", 1) +
                   Symbol("E2", "MaxItems", "Widget::", "EnumConstant", "/src/widget.h", 3) +
                   Symbol("F1", "Layout", "", "Function", "/src/layout.cpp", 5) +
                   Refs("E2", (10, "/src/widget.h", 3, "C1"), (12, "/src/layout.cpp", 7, "F1"));

        var graph = new ClangdYamlConverter(ClangdHierarchyMode.Declared, "/src").Convert(WriteYaml("anon-enum.yaml", yaml), "Ui");

        Assert.That(HasRelationship(graph, "F1", "C1", RelationshipType.Uses), Is.True);
    }

    [Test]
    public void MemberOfAClassDeclaredOutsideTheSourceRoot_IsSkipped_InsteadOfTurningTheClassIntoANamespace()
    {
        // Source root /repo/src, class declared in /repo/include: only the out-of-line definitions of its
        // members match the root. A free function next to them must still be imported.
        var yaml = Symbol("C1", "Widget", "gui::", "Class", "/repo/include/widget.h", 1) +
                   Symbol("M1", "paint", "gui::Widget::", "InstanceMethod", "/repo/include/widget.h", 3, "/repo/src/widget.cpp") +
                   Symbol("M2", "Widget", "gui::Widget::", "Constructor", "/repo/include/widget.h", 2, "/repo/src/widget.cpp") +
                   Symbol("F1", "helper", "gui::", "Function", "/repo/src/widget.cpp", 20, "/repo/src/widget.cpp");

        var converter = new ClangdYamlConverter(ClangdHierarchyMode.Declared, "/repo/src");
        var graph = converter.Convert(WriteYaml("outside.yaml", yaml), "Gui");

        Assert.That(graph.Nodes.ContainsKey("M1"), Is.False);
        Assert.That(graph.Nodes.ContainsKey("M2"), Is.False);
        Assert.That(graph.Nodes.Values.Any(n => n.ElementType == CodeElementType.Namespace && n.Name == "Widget"), Is.False);
        Assert.That(converter.SkippedExternalSymbols, Is.EqualTo(3));
        Assert.That(graph.Nodes["F1"].FullName, Is.EqualTo("Gui.gui._free.helper"));
    }

    [Test]
    public void MemberOfAnAnonymousUnion_IsAttachedToTheEnclosingType()
    {
        // struct Packet { union { int raw; float value; }; }; The unnamed union is no symbol.
        var yaml = Symbol("S1", "Packet", "net::", "Struct", "/src/packet.h", 1) +
                   Symbol("F1", "raw", "net::Packet::(anonymous union)::", "Field", "/src/packet.h", 3) +
                   Symbol("F2", "bits", "net::Packet::(anonymous struct)::(unnamed union)::", "Field", "/src/packet.h", 5);

        var graph = new ClangdYamlConverter(ClangdHierarchyMode.Declared, "/src").Convert(WriteYaml("union.yaml", yaml), "Net");

        Assert.That(graph.Nodes["F1"].Parent?.Id, Is.EqualTo("S1"));
        Assert.That(graph.Nodes["F2"].Parent?.Id, Is.EqualTo("S1"));
        Assert.That(graph.Nodes.Values.Count(n => n.ElementType == CodeElementType.Namespace), Is.EqualTo(1));
    }

    [Test]
    public void MemberOfAPartialSpecialization_IsAttachedToThatSpecialization()
    {
        // template <class Scalar> struct Codec<geo::Cone<Scalar>> { static void Put(); };
        // The specialization's args are spelled as written, its members' Scope uses canonical parameter names.
        var yaml = Symbol("P0", "Codec", "io::", "Struct", "/src/serializer.h", 1) +
                   Symbol("P1", "Codec", "io::", "Struct", "/src/serializer.h", 10, templateArgs: "<geo::Cone<Scalar>>") +
                   Symbol("P2", "Codec", "io::", "Struct", "/src/serializer.h", 20, templateArgs: "<geo::Segment<T>>") +
                   Symbol("P3", "Codec", "io::", "Struct", "/src/serializer.h", 30, templateArgs: "<std::pair<K,V>>") +
                   Symbol("M1", "Put", "io::Codec<geo::Cone<type-parameter-0-0>>::", "StaticMethod", "/src/serializer.h", 11) +
                   Symbol("M2", "Put", "io::Codec<geo::Segment<type-parameter-0-0>>::", "StaticMethod", "/src/serializer.h", 21) +
                   Symbol("M3", "Put", "io::Codec<std::pair<type-parameter-0-0,type-parameter-0-1>>::", "StaticMethod", "/src/serializer.h", 31);

        var graph = new ClangdYamlConverter(ClangdHierarchyMode.Declared, "/src").Convert(WriteYaml("partial.yaml", yaml), "Io");

        Assert.That(graph.Nodes["M1"].Parent?.Id, Is.EqualTo("P1"));
        Assert.That(graph.Nodes["M2"].Parent?.Id, Is.EqualTo("P2"));
        Assert.That(graph.Nodes["M3"].Parent?.Id, Is.EqualTo("P3"));
    }

    [Test]
    public void SpecializedMemberWithoutAClassSymbol_IsAttachedToThePrimaryTemplate()
    {
        // template <> void Cache<Sensor>::Reset() { ... } - an explicitly specialized member
        // function: the class specialization is implicit and has no symbol of its own.
        var yaml = Symbol("T1", "Cache", "app::", "Class", "/src/cache.h", 1) +
                   Symbol("M1", "Reset", "app::Cache<app::Sensor>::", "InstanceMethod", "/src/cache.cpp", 40);

        var graph = new ClangdYamlConverter(ClangdHierarchyMode.Declared, "/src").Convert(WriteYaml("explicit.yaml", yaml), "App");

        Assert.That(graph.Nodes["M1"].Parent?.Id, Is.EqualTo("T1"));
    }

    [Test]
    public void MemberOfAClassDeclaredInsideAFunction_IsAttachedToThatLocalClass()
    {
        // void Sorter::Sort(geo::Point) { struct ByLength { bool operator()(...); }; }
        // The local class has an empty Scope; its members' Scope contains the function, with '::' in the parameters.
        var yaml = Symbol("C1", "Sorter", "app::", "Class", "/src/sorter.h", 1) +
                   Symbol("L1", "ByLength", "", "Struct", "/src/sorter.cpp", 10) +
                   Symbol("M1", "operator()", "app::Sorter::Sort(geo::Point)::ByLength::", "InstanceMethod", "/src/sorter.cpp", 12);

        var graph = new ClangdYamlConverter(ClangdHierarchyMode.Declared, "/src").Convert(WriteYaml("local.yaml", yaml), "App");

        Assert.That(graph.Nodes["M1"].Parent?.Id, Is.EqualTo("L1"));
    }

    [Test]
    public void TypeAliasUsage_LiftsToTheTypesItsDeclarationNames_ThroughAliasesOfAliases()
    {
        // using Points = std::vector<Point>;  using Path = Points;  typedef Map<Key, Value> Table;
        // References inside an alias declaration have the alias as Container. The usages come first here.
        var yaml = Symbol("P", "Point", "geo::", "Class", "/src/point.h", 1) +
                   Symbol("K", "Key", "geo::", "Class", "/src/table.h", 1) +
                   Symbol("V", "Value", "geo::", "Class", "/src/table.h", 2) +
                   Symbol("A1", "Points", "geo::", "TypeAlias", "/src/point.h", 5) +
                   Symbol("A2", "Path", "geo::", "TypeAlias", "/src/point.h", 6) +
                   Symbol("A3", "Table", "geo::", "TypeAlias", "/src/table.h", 4) +
                   Symbol("A4", "Names", "geo::", "TypeAlias", "/src/table.h", 5) +
                   Symbol("F1", "route", "geo::", "Function", "/src/route.cpp", 10) +
                   Refs("A2", (12, "/src/route.cpp", 10, "F1"), (10, "/src/point.h", 6, "A2")) +
                   Refs("A3", (12, "/src/route.cpp", 11, "F1")) +
                   Refs("A4", (12, "/src/route.cpp", 12, "F1")) +
                   Refs("A1", (12, "/src/point.h", 6, "A2")) +
                   Refs("P", (12, "/src/point.h", 5, "A1")) +
                   Refs("K", (12, "/src/table.h", 4, "A3")) +
                   Refs("V", (12, "/src/table.h", 4, "A3"));

        var converter = new ClangdYamlConverter(ClangdHierarchyMode.Declared, "/src");
        var graph = converter.Convert(WriteYaml("alias.yaml", yaml), "Geo");

        Assert.That(graph.Nodes.Keys.Any(id => id.StartsWith('A')), Is.False, "aliases are no nodes");
        Assert.That(graph.Nodes["F1"].Relationships.Select(r => (r.Type, r.TargetId)), Is.EquivalentTo(new[]
        {
            (RelationshipType.Uses, "P"), // Path -> Points -> Point
            (RelationshipType.Uses, "K"), // Table -> Map<Key, Value>
            (RelationshipType.Uses, "V")
        }));
        Assert.That(graph.Nodes["F1"].Relationships.Single(r => r.TargetId == "P").SourceLocations.Single().Line, Is.EqualTo(11));

        // "Names" (A4) only names external types, e.g. std::vector<std::string>: nothing to lift to.
        Assert.That(converter.SkippedUnresolvedReferences, Is.EqualTo(1));
    }

    [Test]
    public void MocOutput_IsNoProjectCode_EvenWhenTheBuildDirectoryIsInsideTheSourceRoot()
    {
        // Q_OBJECT declares qt_static_metacall in a Qt header; moc defines it - and the signal bodies -
        // in build/..._autogen/moc_sensor.cpp, which here lies inside the source root.
        const string moc = "/repo/build/demo_autogen/include/moc_sensor.cpp";
        var yaml = Symbol("S", "Sensor", "", "Class", "/repo/include/sensor.h", 1) +
                   Symbol("SIG", "changed", "Sensor::", "InstanceMethod", "/repo/include/sensor.h", 5, moc) +
                   Symbol("SLOT", "reset", "Sensor::", "InstanceMethod", "/repo/include/sensor.h", 7, "/repo/src/sensor.cpp") +
                   Symbol("META", "qt_static_metacall", "Sensor::", "StaticMethod", "/qt/include/QtCore/qtmetamacros.h", 50, moc) +
                   Symbol("DATA", "qt_meta_data_Sensor", "", "Variable", moc, 20, moc) +
                   Refs("SLOT", (28, moc, 90, "META")) +
                   Refs("S", (12, moc, 120, "SIG"), (12, "/repo/src/sensor.cpp", 3, "SLOT"));

        var converter = new ClangdYamlConverter(ClangdHierarchyMode.Declared, "/repo");
        var graph = converter.Convert(WriteYaml("moc.yaml", yaml), "Demo");

        Assert.That(graph.Nodes.ContainsKey("META"), Is.False);
        Assert.That(graph.Nodes.ContainsKey("DATA"), Is.False);
        Assert.That(graph.Nodes["SIG"].SourceLocations.Select(l => l.File), Is.EqualTo(new[] { "/repo/include/sensor.h" }), "no location in moc output");
        Assert.That(graph.Nodes["SIG"].Relationships, Is.Empty, "the signal body moc generated is no dependency");
        Assert.That(HasRelationship(graph, "SLOT", "S", RelationshipType.Uses), Is.True);
    }

    [Test]
    public void FactoryMethod_CreatesItsOwnType_ButADelegatingConstructorDoesNot()
    {
        // Point::origin() { return Point(0, 0); }   Point::Point() : Point(0, 0) {}
        var yaml = Symbol("P", "Point", "geo::", "Class", "/src/point.h", 1) +
                   Symbol("C2", "Point", "geo::Point::", "Constructor", "/src/point.h", 3) +
                   Symbol("C0", "Point", "geo::Point::", "Constructor", "/src/point.h", 2) +
                   Symbol("F", "origin", "geo::Point::", "StaticMethod", "/src/point.h", 4) +
                   Refs("C2", (28, "/src/point.cpp", 3, "C0"), (28, "/src/point.cpp", 8, "F"));

        var graph = new ClangdYamlConverter(ClangdHierarchyMode.Declared, "/src").Convert(WriteYaml("factory.yaml", yaml), "Geo");

        Assert.That(HasRelationship(graph, "F", "C2", RelationshipType.Calls), Is.True);
        Assert.That(HasRelationship(graph, "F", "P", RelationshipType.Creates), Is.True);
        Assert.That(HasRelationship(graph, "C0", "C2", RelationshipType.Calls), Is.True);
        Assert.That(HasRelationship(graph, "C0", "P", RelationshipType.Creates), Is.False);
    }

    [Test]
    public void FunctionPassedWithoutACall_BecomesUsesWithIsMethodGroup_WhenTheSourceIsReadable()
    {
        string[] lines =
        [
            "void Worker::start()",
            "{",
            "    std::thread thread(&Worker::run, this);",
            "    run();",
            "    registerCallback(onEvent);",
            "    registerCallback(&::onEvent);",
            "    onEvent ();",
            "}"
        ];
        var sourcePath = Path.Combine(_tempDir, "worker.cpp");
        File.WriteAllText(sourcePath, string.Join("\r\n", lines));
        var file = "/" + sourcePath.Replace('\\', '/');

        // References as clangd reports them: Kind 28 (Call | Spelled | Reference) on the name token, 0-based.
        string RefsAt(string targetId, string name, params int[] refLines)
        {
            var text = $"--- !Refs\nID:              {targetId}\nReferences:\n";
            foreach (var line in refLines)
            {
                var column = lines[line].IndexOf(name, StringComparison.Ordinal);
                text +=$"  - Kind:            28\n    Location:\n      FileURI:         'file://{file}'\n" +
                        $"      Start:\n        Line:            {line}\n        Column:          {column}\n" +
                        "    Container:\n      ID:              M_START\n";
            }

            return text + "...\n";
        }

        var yaml = Symbol("W", "Worker", "", "Class", file, 0) +
                   Symbol("M_START", "start", "Worker::", "InstanceMethod", file, 0) +
                   Symbol("M_RUN", "run", "Worker::", "InstanceMethod", file, 0) +
                   Symbol("F_ON", "onEvent", "", "Function", file, 0) +
                   RefsAt("M_RUN", "run", 2, 3) +
                   RefsAt("F_ON", "onEvent", 4, 5, 6);

        var graph = new ClangdYamlConverter(ClangdHierarchyMode.Declared, _tempDir).Convert(WriteYaml("pointers.yaml", yaml), "Demo");
        var start = graph.Nodes["M_START"];

        string Edge(string targetId, RelationshipType type)
        {
            var relationship = start.Relationships.SingleOrDefault(r => r.TargetId == targetId && r.Type == type);
            return relationship is null ? "none" : $"{relationship.Attributes} @{string.Join(",", relationship.SourceLocations.Select(l => l.Line))}";
        }

        Assert.That(Edge("M_RUN", RelationshipType.Uses), Is.EqualTo("IsMethodGroup @3"), "&Worker::run");
        Assert.That(Edge("M_RUN", RelationshipType.Calls), Is.EqualTo("None @4"), "run()");
        Assert.That(Edge("F_ON", RelationshipType.Uses), Is.EqualTo("IsMethodGroup @5,6"), "decay and &::onEvent");
        Assert.That(Edge("F_ON", RelationshipType.Calls), Is.EqualTo("None @7"), "a call with a space before the parenthesis");

        // Without the source on disk nothing can be checked: the edges stay as clangd reported them.
        File.Delete(sourcePath);
        var unreadable = new ClangdYamlConverter(ClangdHierarchyMode.Declared, _tempDir).Convert(WriteYaml("pointers2.yaml", yaml), "Demo");
        Assert.That(unreadable.Nodes["M_START"].Relationships.All(r => r.Type == RelationshipType.Calls), Is.True);
    }

    [TestCase("std::thread t(&Worker::run, this);", "run", true)]
    [TestCase("registerCallback(&::onEvent);", "onEvent", true)]
    [TestCase("registerCallback(onEvent);", "onEvent", true)]
    [TestCase("registerCallback(onEvent<int>);", "onEvent", true)]
    [TestCase("registerCallback(&onEvent<int>);", "onEvent", true)]
    [TestCase("auto f = onEvent;", "onEvent", true)]
    [TestCase("onEvent();", "onEvent", false)]
    [TestCase("onEvent<int>(1);", "onEvent", false)]
    [TestCase("(onEvent)();", "onEvent", false)]
    [TestCase("(onEvent) (1, 2);", "onEvent", false)]
    [TestCase("(&onEvent)();", "onEvent", false)]
    [TestCase("auto m = (std::max)(a, b);", "max", false)]
    [TestCase("bool b = x && onEvent;", "onEvent", false)]
    [TestCase("return onEvent;", "onEvent", false)] // conservative: stays Calls
    public void FunctionReferenceWithoutCall_IsRecognizedFromTheSource(string line, string name, bool expected)
    {
        var source = new QtSourceScanner.SourceIndex(line);
        var column = line.IndexOf(name, StringComparison.Ordinal);

        Assert.That(QtSourceScanner.IsFunctionReferenceWithoutCallAt(source, 0, column, name), Is.EqualTo(expected));
    }

    [Test]
    public void LocalClassesOfTheSameName_KeepTheirOwnMembers()
    {
        // Two functions in two files each declare "struct Helper"; there is a global Helper as well.
        var yaml = Symbol("G", "Helper", "", "Struct", "/src/helper.h", 1) +
                   Symbol("L1", "Helper", "", "Struct", "/src/a.cpp", 10) +
                   Symbol("L2", "Helper", "", "Struct", "/src/b.cpp", 20) +
                   Symbol("M1", "run", "app::A::f()::Helper::", "InstanceMethod", "/src/a.cpp", 11) +
                   Symbol("M2", "run", "app::B::g(int)::Helper::", "InstanceMethod", "/src/b.cpp", 21);

        var graph = new ClangdYamlConverter(ClangdHierarchyMode.Declared, "/src").Convert(WriteYaml("locals.yaml", yaml), "App");

        Assert.That(graph.Nodes["M1"].Parent?.Id, Is.EqualTo("L1"));
        Assert.That(graph.Nodes["M2"].Parent?.Id, Is.EqualTo("L2"));
    }

    [Test]
    public void TypeAliasNamingAFunction_IsOnlyUsed_NeitherCalledNorCreated()
    {
        // using Origin = decltype(makePoint());  using Copy = decltype(Point(0, 0));
        var yaml = Symbol("P", "Point", "geo::", "Class", "/src/point.h", 1) +
                   Symbol("C", "Point", "geo::Point::", "Constructor", "/src/point.h", 2) +
                   Symbol("F", "makePoint", "geo::", "Function", "/src/point.h", 5) +
                   Symbol("A1", "Origin", "geo::", "TypeAlias", "/src/point.h", 6) +
                   Symbol("A2", "Copy", "geo::", "TypeAlias", "/src/point.h", 7) +
                   Symbol("U", "use", "geo::", "Function", "/src/use.cpp", 1) +
                   Refs("F", (28, "/src/point.h", 6, "A1")) +
                   Refs("C", (28, "/src/point.h", 7, "A2")) +
                   Refs("A1", (12, "/src/use.cpp", 2, "U")) +
                   Refs("A2", (12, "/src/use.cpp", 3, "U"));

        var graph = new ClangdYamlConverter(ClangdHierarchyMode.Declared, "/src").Convert(WriteYaml("decltype.yaml", yaml), "Geo");

        Assert.That(graph.Nodes["U"].Relationships.Select(r => (r.Type, r.TargetId)), Is.EquivalentTo(new[]
        {
            (RelationshipType.Uses, "F"),
            (RelationshipType.Uses, "P")
        }));
    }

    [Test]
    public void ConstructorInitializingAnIndirectVirtualBase_CreatesNothing()
    {
        // struct Base { Base(); };  struct Mid : virtual Base {};  struct Last : Mid { Last() : Base() {} };
        var yaml = Symbol("B", "Base", "", "Struct", "/src/b.h", 1) +
                   Symbol("BC", "Base", "Base::", "Constructor", "/src/b.h", 2) +
                   Symbol("M", "Mid", "", "Struct", "/src/b.h", 3) +
                   Symbol("L", "Last", "", "Struct", "/src/b.h", 4) +
                   Symbol("LC", "Last", "Last::", "Constructor", "/src/b.h", 5) +
                   Refs("BC", (28, "/src/b.h", 5, "LC")) +
                   BaseOf("B", "M") +
                   BaseOf("M", "L");

        var graph = new ClangdYamlConverter(ClangdHierarchyMode.Declared, "/src").Convert(WriteYaml("virtual.yaml", yaml), "Geo");

        Assert.That(HasRelationship(graph, "LC", "BC", RelationshipType.Calls), Is.True);
        Assert.That(HasRelationship(graph, "LC", "B", RelationshipType.Creates), Is.False);
    }

    [Test]
    public void SplitScope_DoesNotCutInsideTemplateArgumentsOrFunctionParameters()
    {
        Assert.That(ClangdYamlConverter.SplitScope("A::f(geo::Point,std::vector<int>)::Local::"),
            Is.EqualTo(new[] { "A", "f(geo::Point,std::vector<int>)", "Local" }));
        Assert.That(ClangdYamlConverter.SplitScope("io::S<std::pair<K, V>>::"),
            Is.EqualTo(new[] { "io", "S<std::pair<K,V>>" }));
    }
}
