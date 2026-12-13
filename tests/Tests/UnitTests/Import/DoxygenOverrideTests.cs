using CSharpCodeAnalyst.CodeGraph.Exploration;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Importers.Doxygen;

namespace CodeParserTests.UnitTests.Import;

/// <summary>
///     Overridden virtual members. doxygen writes a "reimplements" entry on the overriding memberdef and
///     marks the base member with virt="virtual" / "pure-virtual"; the XML below follows what doxygen
///     1.9.8 writes for this C++ code:
///     <code>
///     class Store_I        { public: virtual void OnDispatch(int) = 0; };
///     class AbstractStore_C : public Store_I { public: void OnDispatch(int) override; // calls Handle
///                                               protected: virtual void Handle(int); };
///     class ConfigStore_C   : public AbstractStore_C { protected: void Handle(int) override; };
///     class Dispatcher_C    { public: void Dispatch(Store_I* s, int a) { s->OnDispatch(a); } };
///     </code>
///     The caller only ever sees the base member. Without the override edges a call chain ends there,
///     which in a real code base broke every chain through a virtual call.
/// </summary>
[TestFixture]
public class DoxygenOverrideTests
{
    private const string StoreOnDispatch = "store_I_OnDispatch";
    private const string AbstractOnDispatch = "abstractStore_OnDispatch";
    private const string AbstractHandle = "abstractStore_Handle";
    private const string ConfigHandle = "configStore_Handle";
    private const string ConfigEvent = "configStore_event";
    private const string Dispatch = "dispatcher_Dispatch";

    private CSharpCodeAnalyst.CodeGraph.Graph.CodeGraph _graph = null!;
    private string _xmlDirectory = null!;

    [OneTimeSetUp]
    public void SetUp()
    {
        _xmlDirectory = Path.Combine(Path.GetTempPath(), "DoxygenOverrideTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_xmlDirectory);

        WriteXml("index.xml", """
            <doxygenindex version="1.9.8">
              <compound refid="namespaceflux" kind="namespace"><name>flux</name></compound>
              <compound refid="classflux_1_1Store__I" kind="class"><name>flux::Store_I</name></compound>
              <compound refid="classflux_1_1AbstractStore__C" kind="class"><name>flux::AbstractStore_C</name></compound>
              <compound refid="classflux_1_1ConfigStore__C" kind="class"><name>flux::ConfigStore_C</name></compound>
              <compound refid="classflux_1_1Dispatcher__C" kind="class"><name>flux::Dispatcher_C</name></compound>
            </doxygenindex>
            """);

        WriteXml("namespaceflux.xml", """
            <doxygen><compounddef id="namespaceflux" kind="namespace" language="C++"><compoundname>flux</compoundname></compounddef></doxygen>
            """);

        WriteXml("classflux_1_1Store__I.xml", $"""
            <doxygen>
              <compounddef id="classflux_1_1Store__I" kind="class" language="C++">
                <compoundname>flux::Store_I</compoundname>
                <sectiondef kind="public-func">
                  <memberdef kind="function" id="{StoreOnDispatch}" virt="pure-virtual"><type>void</type><name>OnDispatch</name>
                    <reimplementedby refid="{AbstractOnDispatch}">OnDispatch</reimplementedby>
                  </memberdef>
                </sectiondef>
              </compounddef>
            </doxygen>
            """);

        WriteXml("classflux_1_1AbstractStore__C.xml", $"""
            <doxygen>
              <compounddef id="classflux_1_1AbstractStore__C" kind="class" language="C++">
                <compoundname>flux::AbstractStore_C</compoundname>
                <basecompoundref refid="classflux_1_1Store__I" prot="public" virt="non-virtual">flux::Store_I</basecompoundref>
                <sectiondef kind="public-func">
                  <memberdef kind="function" id="{AbstractOnDispatch}" virt="virtual"><type>void</type><name>OnDispatch</name>
                    <reimplements refid="{StoreOnDispatch}">OnDispatch</reimplements>
                    <references refid="{AbstractHandle}">Handle</references>
                  </memberdef>
                </sectiondef>
                <sectiondef kind="protected-func">
                  <memberdef kind="function" id="{AbstractHandle}" virt="virtual"><type>void</type><name>Handle</name>
                    <reimplementedby refid="{ConfigHandle}">Handle</reimplementedby>
                  </memberdef>
                </sectiondef>
              </compounddef>
            </doxygen>
            """);

        // ConfigStore_C::event overrides a member of an external base (think QObject::event) - its
        // refid is not part of the graph.
        WriteXml("classflux_1_1ConfigStore__C.xml", $"""
            <doxygen>
              <compounddef id="classflux_1_1ConfigStore__C" kind="class" language="C++">
                <compoundname>flux::ConfigStore_C</compoundname>
                <basecompoundref refid="classflux_1_1AbstractStore__C" prot="public" virt="non-virtual">flux::AbstractStore_C</basecompoundref>
                <sectiondef kind="protected-func">
                  <memberdef kind="function" id="{ConfigHandle}" virt="virtual"><type>void</type><name>Handle</name>
                    <reimplements refid="{AbstractHandle}">Handle</reimplements>
                  </memberdef>
                  <memberdef kind="function" id="{ConfigEvent}" virt="virtual"><type>bool</type><name>event</name>
                    <reimplements refid="classQObject_1a_external">event</reimplements>
                  </memberdef>
                </sectiondef>
              </compounddef>
            </doxygen>
            """);

        WriteXml("classflux_1_1Dispatcher__C.xml", $"""
            <doxygen>
              <compounddef id="classflux_1_1Dispatcher__C" kind="class" language="C++">
                <compoundname>flux::Dispatcher_C</compoundname>
                <sectiondef kind="public-func">
                  <memberdef kind="function" id="{Dispatch}" virt="non-virtual"><type>void</type><name>Dispatch</name>
                    <references refid="{StoreOnDispatch}">OnDispatch</references>
                  </memberdef>
                </sectiondef>
              </compounddef>
            </doxygen>
            """);

        _graph = new DoxygenXmlConverter().Convert(_xmlDirectory, "Demo");
    }

    [OneTimeTearDown]
    public void TearDown()
    {
        Directory.Delete(_xmlDirectory, true);
    }

    [Test]
    public void OverridingAPureVirtualMember_Implements()
    {
        Assert.That(Relationships(), Does.Contain((AbstractOnDispatch, RelationshipType.Implements, StoreOnDispatch)));
    }

    [Test]
    public void OverridingAVirtualMember_Overrides()
    {
        Assert.That(Relationships(), Does.Contain((ConfigHandle, RelationshipType.Overrides, AbstractHandle)));
    }

    [Test]
    public void AnExternalBaseMember_IsSkipped()
    {
        Assert.That(Relationships().Where(r => r.Source == ConfigEvent), Is.Empty);
    }

    /// <summary>
    ///     The point of it: from the overriding Handle back to the dispatcher, although the dispatcher
    ///     only calls Store_I::OnDispatch and AbstractStore_C::OnDispatch only calls its own Handle.
    /// </summary>
    [Test]
    public void IncomingCallTracing_CrossesTheVirtualCalls()
    {
        var explorer = new CodeGraphExplorer();
        explorer.LoadCodeGraph(_graph);

        var result = explorer.FollowIncomingCallsHeuristically(ConfigHandle);

        Assert.That(result.Elements.Select(e => e.Id), Is.SupersetOf(new[] { AbstractOnDispatch, Dispatch }));
    }

    private List<(string Source, RelationshipType Type, string Target)> Relationships()
    {
        return _graph.GetAllRelationships().Select(r => (r.SourceId, r.Type, r.TargetId)).ToList();
    }

    private void WriteXml(string fileName, string content)
    {
        File.WriteAllText(Path.Combine(_xmlDirectory, fileName), content);
    }
}
