using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Importers.Doxygen;

namespace CodeParserTests.UnitTests.Import;

/// <summary>
///     Two namespace compounds whose names only differ in whitespace. Found in a real C++ code base:
///     doxygen reported a namespace "UniversalReg " (refid namespaceUniversalReg_01 - doxygen encodes a
///     space as "_01") next to "UniversalReg", presumably from a macro after the name. The converter
///     strips whitespace from names, so both land on the same path. The declared mode then crashed
///     with "The given key 'namespaceUniversalReg_01' was not present in the dictionary".
/// </summary>
[TestFixture]
public class DoxygenNamespaceCollisionTests
{
    [OneTimeSetUp]
    public void SetUp()
    {
        _xmlDirectory = Path.Combine(Path.GetTempPath(), "DoxygenNamespaceCollisionTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_xmlDirectory);

        WriteXml("index.xml", """
            <doxygenindex version="1.9.8">
              <compound refid="namespaceapp" kind="namespace"><name>app</name></compound>
              <compound refid="namespaceapp_01" kind="namespace"><name>app </name></compound>
            </doxygenindex>
            """);

        WriteXml("namespaceapp.xml", """
            <doxygen>
              <compounddef id="namespaceapp" kind="namespace" language="C++">
                <compoundname>app</compoundname>
                <sectiondef kind="func">
                  <memberdef kind="function" id="namespaceapp_1afirst"><type>void</type><name>first</name>
                    <location file="src/a.cpp" line="3" column="1"/>
                  </memberdef>
                </sectiondef>
              </compounddef>
            </doxygen>
            """);

        WriteXml("namespaceapp_01.xml", """
            <doxygen>
              <compounddef id="namespaceapp_01" kind="namespace" language="C++">
                <compoundname>app </compoundname>
                <sectiondef kind="func">
                  <memberdef kind="function" id="namespaceapp_01_1asecond"><type>void</type><name>second</name>
                    <location file="src/b.cpp" line="5" column="1"/>
                  </memberdef>
                </sectiondef>
              </compounddef>
            </doxygen>
            """);
    }

    [OneTimeTearDown]
    public void TearDown()
    {
        Directory.Delete(_xmlDirectory, true);
    }

    private string _xmlDirectory = null!;

    [Test]
    public void BothCompounds_ShareOneNamespace_InDeclaredMode()
    {
        var graph = new DoxygenXmlConverter().Convert(_xmlDirectory, "Demo");

        var namespaces = graph.Nodes.Values.Where(n => n.ElementType == CodeElementType.Namespace && n.FullName == "Demo.app").ToList();
        Assert.Multiple(() =>
        {
            Assert.That(namespaces, Has.Count.EqualTo(1));
            Assert.That(namespaces.Single().Children.Select(c => c.Name), Is.EquivalentTo(new[] { "first", "second" }));
            Assert.That(graph.Nodes.ContainsKey("namespaceapp_01"), Is.False, "no second node for the same namespace");
        });
    }

    private void WriteXml(string fileName, string content)
    {
        File.WriteAllText(Path.Combine(_xmlDirectory, fileName), content);
    }
}
