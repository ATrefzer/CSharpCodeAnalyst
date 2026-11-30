using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Importers.Doxygen;

namespace CodeParserTests.UnitTests.Import;

/// <summary>
///     Verifies what doxygen reports natively for Qt signals and slots without reading any source
///     files: <c>kind="signal"</c> becomes <see cref="CodeElementType.Event" /> (referenced via
///     <see cref="RelationshipType.Uses" />) and <c>kind="slot"</c> becomes
///     <see cref="CodeElementType.Method" /> (referenced via <see cref="RelationshipType.Calls" />).
/// </summary>
[TestFixture]
public class DoxygenQtSignalSlotTests
{
    private const string MeasureId = "sensor_measure";
    private const string ValueChangedId = "sensor_valueChanged";
    private const string AttachId = "display_attach";
    private const string ShowValueId = "display_showValue";

    private string _xmlDirectory = null!;

    [SetUp]
    public void SetUp()
    {
        _xmlDirectory = Path.Combine(Path.GetTempPath(), "DoxygenQtSignalSlotTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_xmlDirectory);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_xmlDirectory))
        {
            Directory.Delete(_xmlDirectory, true);
        }
    }

    [Test]
    public void NativeDoxygenSignalsAndSlots_AreMappedWithoutReadingSources()
    {
        WriteXml("index.xml", """
                              <doxygenindex>
                                <compound refid="class_sensor" kind="class"><name>demo::Sensor</name></compound>
                                <compound refid="class_display" kind="class"><name>demo::Display</name></compound>
                              </doxygenindex>
                              """);

        WriteXml("class_sensor.xml", $"""
                                      <doxygen>
                                        <compounddef id="class_sensor" kind="class">
                                          <compoundname>demo::Sensor</compoundname>
                                          <sectiondef kind="public-func">
                                            <memberdef kind="function" id="{MeasureId}">
                                              <type>void</type>
                                              <name>measure</name>
                                              <references refid="{ValueChangedId}">valueChanged</references>
                                            </memberdef>
                                          </sectiondef>
                                          <sectiondef kind="signal">
                                            <memberdef kind="signal" id="{ValueChangedId}">
                                              <type>void</type>
                                              <name>valueChanged</name>
                                            </memberdef>
                                          </sectiondef>
                                        </compounddef>
                                      </doxygen>
                                      """);

        WriteXml("class_display.xml", $"""
                                       <doxygen>
                                         <compounddef id="class_display" kind="class">
                                           <compoundname>demo::Display</compoundname>
                                           <sectiondef kind="public-func">
                                             <memberdef kind="function" id="{AttachId}">
                                               <type>void</type>
                                               <name>attach</name>
                                               <references refid="{ValueChangedId}">valueChanged</references>
                                               <references refid="{ShowValueId}">showValue</references>
                                             </memberdef>
                                           </sectiondef>
                                           <sectiondef kind="public-slot">
                                             <memberdef kind="slot" id="{ShowValueId}">
                                               <type>void</type>
                                               <name>showValue</name>
                                             </memberdef>
                                           </sectiondef>
                                         </compounddef>
                                       </doxygen>
                                       """);

        var graph = new DoxygenXmlConverter().Convert(_xmlDirectory, "Demo");

        Assert.Multiple(() =>
        {
            Assert.That(graph.Nodes[ValueChangedId].ElementType, Is.EqualTo(CodeElementType.Event));
            Assert.That(graph.Nodes[ShowValueId].ElementType, Is.EqualTo(CodeElementType.Method));

            Assert.That(graph.Nodes[MeasureId].Relationships.Any(r => r.TargetId == ValueChangedId && r.Type == RelationshipType.Uses), Is.True);
            Assert.That(graph.Nodes[AttachId].Relationships.Any(r => r.TargetId == ValueChangedId && r.Type == RelationshipType.Uses), Is.True);
            Assert.That(graph.Nodes[AttachId].Relationships.Any(r => r.TargetId == ShowValueId && r.Type == RelationshipType.Calls), Is.True);
        });
    }

    private void WriteXml(string fileName, string content)
    {
        File.WriteAllText(Path.Combine(_xmlDirectory, fileName), content);
    }
}
