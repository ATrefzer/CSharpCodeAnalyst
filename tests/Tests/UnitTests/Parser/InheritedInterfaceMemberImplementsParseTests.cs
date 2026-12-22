using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CodeParserTests.UnitTests.Parser;

/// <summary>
///     Verifies that member-level <see cref="RelationshipType.Implements" /> edges are only emitted
///     when the type declaring the implementing member actually implements the target interface.
///     In C#, a derived class (<c>class Derived : Base, IContract</c>) can satisfy <c>IContract</c>
///     via an inherited public member of <c>Base</c> even though <c>Base</c> does not implement
///     <c>IContract</c>. Emitting <c>Base.Member -Implements-&gt; IContract.Member</c> would create a
///     false reverse dependency (and even cross-assembly cycles) from <c>Base</c> to <c>IContract</c>.
/// </summary>
[TestFixture]
public class InheritedInterfaceMemberImplementsParseTests : InMemoryParseTestBase
{
    protected override string Code => """
                                      using System;
                                      using System.ComponentModel;

                                      namespace Demo;

                                      // Reported ViewModelBase / IVMRibbonViewTab scenario (events).
                                      public interface IViewModelBase : INotifyPropertyChanged { }

                                      public class ViewModelBase : IViewModelBase
                                      {
                                          public event PropertyChangedEventHandler? PropertyChanged;
                                      }

                                      public interface IVMRibbonViewTab
                                      {
                                          event PropertyChangedEventHandler? PropertyChanged;
                                      }

                                      public class VMRibbonViewTab : ViewModelBase, IVMRibbonViewTab
                                      {
                                      }

                                      // Derived class that declares its own event still implements the interface event.
                                      public class DerivedWithOwnEvent : ViewModelBase, IVMRibbonViewTab
                                      {
                                          public new event PropertyChangedEventHandler? PropertyChanged;
                                      }

                                      // Same bug pattern for methods and properties.
                                      public class UnrelatedBase
                                      {
                                          public void Execute() { }
                                          public string Title { get; set; } = "";
                                      }

                                      public interface IContract
                                      {
                                          void Execute();
                                          string Title { get; set; }
                                      }

                                      public class DerivedSatisfyingViaBase : UnrelatedBase, IContract
                                      {
                                      }

                                      // Generic base that does NOT implement IGenericContract<T>.
                                      public interface IGenericContract<T>
                                      {
                                          void Handle(T item);
                                      }

                                      public class UnrelatedGenericBase<T>
                                      {
                                          public void Handle(T item) { }
                                      }

                                      public class DerivedGenericViaBase : UnrelatedGenericBase<int>, IGenericContract<int>
                                      {
                                      }

                                      // Control group: base class genuinely implements the interface (non-generic and generic).
                                      public interface ILegitContract
                                      {
                                          event EventHandler? Changed;
                                          void Run();
                                          int Count { get; }
                                      }

                                      public class LegitBase : ILegitContract
                                      {
                                          public event EventHandler? Changed;
                                          public void Run() { }
                                          public int Count => 1;
                                      }

                                      public class LegitDerived : LegitBase
                                      {
                                      }

                                      public class LegitGenericBase<T> : IGenericContract<T>
                                      {
                                          public void Handle(T item) { }
                                      }

                                      public class LegitGenericDerived : LegitGenericBase<int>
                                      {
                                      }

                                      // Inherits the connection between UnrelatedBase and IContract, adds nothing to it.
                                      public class FurtherDown : DerivedSatisfyingViaBase
                                      {
                                      }

                                      // Two constructions of one interface, each brought in by a different type.
                                      public class TwoHandlers
                                      {
                                          public void Handle(int item) { }
                                          public void Handle(string item) { }
                                      }

                                      public class HandlesInt : TwoHandlers, IGenericContract<int>
                                      {
                                      }

                                      public class HandlesBoth : HandlesInt, IGenericContract<string>
                                      {
                                      }
                                      """;

    [Test]
    public void InheritedEvent_WhenBaseDoesNotImplementInterface_CreatesNoMemberImplementsEdge()
    {
        var implements = RelsOf(RelationshipType.Implements);

        Assert.Multiple(() =>
        {
            Assert.That(implements, Does.Not.Contain("ViewModelBase.PropertyChanged -> IVMRibbonViewTab.PropertyChanged"));
            Assert.That(implements, Does.Contain("ViewModelBase -> IViewModelBase"));
            Assert.That(implements, Does.Contain("VMRibbonViewTab -> IVMRibbonViewTab"));
            Assert.That(RelsOf(RelationshipType.Inherits), Does.Contain("VMRibbonViewTab -> ViewModelBase"));
        });
    }

    [Test]
    public void DerivedOwnEvent_CreatesMemberImplementsEdge()
    {
        Assert.That(RelsOf(RelationshipType.Implements),
            Does.Contain("DerivedWithOwnEvent.PropertyChanged -> IVMRibbonViewTab.PropertyChanged"));
    }

    [Test]
    public void InheritedMethodAndProperty_WhenBaseDoesNotImplementInterface_CreateNoMemberImplementsEdges()
    {
        var implements = RelsOf(RelationshipType.Implements);

        Assert.Multiple(() =>
        {
            Assert.That(implements, Does.Not.Contain("UnrelatedBase.Execute -> IContract.Execute"));
            Assert.That(implements, Does.Not.Contain("UnrelatedBase.Title.get_Title -> IContract.Title.get_Title"));
            Assert.That(implements, Does.Not.Contain("UnrelatedBase.Title.set_Title -> IContract.Title.set_Title"));
            Assert.That(implements, Does.Contain("DerivedSatisfyingViaBase -> IContract"));
        });
    }

    [Test]
    public void InheritedGenericMethod_WhenBaseDoesNotImplementInterface_CreatesNoMemberImplementsEdge()
    {
        var implements = RelsOf(RelationshipType.Implements);

        Assert.Multiple(() =>
        {
            Assert.That(implements, Does.Not.Contain("UnrelatedGenericBase<T>.Handle -> IGenericContract<T>.Handle"));
            Assert.That(implements, Does.Contain("DerivedGenericViaBase -> IGenericContract<T>"));
        });
    }

    [Test]
    public void LegitimateBaseImplementation_KeepsMemberImplementsEdges()
    {
        var implements = RelsOf(RelationshipType.Implements);

        Assert.Multiple(() =>
        {
            Assert.That(implements, Does.Contain("LegitBase.Changed -> ILegitContract.Changed"));
            Assert.That(implements, Does.Contain("LegitBase.Run -> ILegitContract.Run"));
            Assert.That(implements, Does.Contain("LegitBase.Count.get_Count -> ILegitContract.Count.get_Count"));
            Assert.That(implements, Does.Contain("LegitGenericBase<T>.Handle -> IGenericContract<T>.Handle"));
        });
    }

    /// <summary>
    ///     The pairs without an edge are recorded beside the graph, because a call to the interface member
    ///     still runs the inherited one. Genuine implementations have their edge and must not show up here,
    ///     and neither must a type that only inherits the connection (FurtherDown).
    /// </summary>
    [Test]
    public void InheritedMembers_AreRecordedBesideTheGraph()
    {
        var recorded = ExternalContracts.InheritedImplementations
            .Select(i => $"{PathOf(Graph.Nodes[i.MemberId])} -> {PathOf(Graph.Nodes[i.ContractMemberId])} by {PathOf(Graph.Nodes[i.ImplementingTypeId])}");

        Assert.That(recorded, Is.EquivalentTo(new[]
        {
            "ViewModelBase.PropertyChanged -> IVMRibbonViewTab.PropertyChanged by VMRibbonViewTab",
            "UnrelatedBase.Execute -> IContract.Execute by DerivedSatisfyingViaBase",
            "UnrelatedBase.Title.get_Title -> IContract.Title.get_Title by DerivedSatisfyingViaBase",
            "UnrelatedBase.Title.set_Title -> IContract.Title.set_Title by DerivedSatisfyingViaBase",
            "UnrelatedGenericBase<T>.Handle -> IGenericContract<T>.Handle by DerivedGenericViaBase",
            "TwoHandlers.Handle -> IGenericContract<T>.Handle by HandlesInt",
            "TwoHandlers.Handle -> IGenericContract<T>.Handle by HandlesBoth"
        }));
    }
}
