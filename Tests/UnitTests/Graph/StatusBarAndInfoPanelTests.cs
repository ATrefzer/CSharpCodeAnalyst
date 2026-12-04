using CSharpCodeAnalyst.CodeGraph.Exploration;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Configuration;
using CSharpCodeAnalyst.Features.Graph;
using CSharpCodeAnalyst.Features.Graph.Filtering;
using CSharpCodeAnalyst.Features.Info;
using CSharpCodeAnalyst.Features.Refactoring;
using CSharpCodeAnalyst.Shared;
using CSharpCodeAnalyst.Shared.Messages;

namespace CodeParserTests.UnitTests.Graph;

[TestFixture]
public class StatusBarAndInfoPanelTests
{
    private static (GraphViewModel ViewModel, GraphViewState State) CreateGraphViewModel()
    {
        var state = new GraphViewState();
        var bus = new MessageBus();
        var refactoring = new RefactoringService(new RefactoringInteraction(), bus);
        var vm = new GraphViewModel(state, new CodeGraphExplorer(), bus, new AppSettings(), refactoring);
        return (vm, state);
    }

    [Test]
    public void GraphViewModel_HideFilterStatus_UpdatesAndListsHiddenTypesInTooltip()
    {
        var (vm, state) = CreateGraphViewModel();
        var changedProps = new List<string?>();
        vm.PropertyChanged += (_, e) => changedProps.Add(e.PropertyName);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsHideFilterActive, Is.False);
            Assert.That(vm.ActiveHideFilterCount, Is.EqualTo(0));
            Assert.That(vm.HideFilterStatusText, Is.EqualTo("Hide filter: Off"));
            Assert.That(vm.HideFilterStatusTooltip, Does.Contain("No hide filters active"));
        });

        var filter = new GraphHideFilter
        {
            HiddenElementTypes = [CodeElementType.Field, CodeElementType.Property],
            HiddenRelationshipTypes = [RelationshipType.UsesAttribute]
        };
        state.SetHideFilter(filter);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsHideFilterActive, Is.True);
            Assert.That(vm.ActiveHideFilterCount, Is.EqualTo(3));
            Assert.That(vm.HideFilterStatusText, Is.EqualTo("Hide filter: 3 active"));
            Assert.That(vm.HideFilterStatusTooltip, Does.Contain("Field, Property"));
            Assert.That(vm.HideFilterStatusTooltip, Does.Contain("UsesAttribute"));
            Assert.That(changedProps, Does.Contain(nameof(GraphViewModel.IsHideFilterActive)));
            Assert.That(changedProps, Does.Contain(nameof(GraphViewModel.HideFilterStatusText)));
            Assert.That(changedProps, Does.Contain(nameof(GraphViewModel.HideFilterStatusTooltip)));
        });
    }

    [Test]
    public void GraphViewModel_CanvasStatusText_TracksNodesEdgesAndSelection()
    {
        var (vm, state) = CreateGraphViewModel();
        Assert.That(vm.CanvasStatusText, Is.EqualTo("Canvas: empty"));

        var graph = new CodeGraph();
        var a = new CodeElement("a", CodeElementType.Class, "A", "A", null);
        var b = new CodeElement("b", CodeElementType.Class, "B", "B", null);
        a.Relationships.Add(new Relationship("a", "b", RelationshipType.Uses));
        graph.Nodes["a"] = a;
        graph.Nodes["b"] = b;

        state.LoadSession(graph, new PresentationState());
        Assert.That(vm.CanvasStatusText, Is.EqualTo("Canvas: 2 nodes · 1 edges"));

        var selectionNotified = false;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GraphViewModel.CanvasStatusText))
            {
                selectionNotified = true;
            }
        };

        state.SetSelection(["a"]);
        Assert.Multiple(() =>
        {
            Assert.That(selectionNotified, Is.True);
            Assert.That(vm.CanvasStatusText, Is.EqualTo("Canvas: 2 nodes · 1 edges (1 selected)"));
        });
    }

    [Test]
    public void InfoPanelViewModel_DefersQuickInfoWhileHiddenAndFlushesOnExpand()
    {
        var vm = new InfoPanelViewModel();
        var initial = vm.QuickInfo;
        var notifiedCount = 0;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(InfoPanelViewModel.QuickInfo))
            {
                notifiedCount++;
            }
        };

        vm.Hide(true);

        var updated = new List<QuickInfo> { new() { Title = "OrderService" } };
        vm.HandleUpdateQuickInfo(new QuickInfoUpdateRequest(updated));

        // While hidden, UI property is untouched (no wasted WPF layout/binding updates).
        Assert.Multiple(() =>
        {
            Assert.That(vm.QuickInfo, Is.SameAs(initial));
            Assert.That(notifiedCount, Is.EqualTo(0));
        });

        // Expanding immediately flushes the latest QuickInfo.
        vm.Hide(false);
        Assert.Multiple(() =>
        {
            Assert.That(vm.QuickInfo, Is.SameAs(updated));
            Assert.That(notifiedCount, Is.EqualTo(1));
        });
    }
}
