using CSharpCodeAnalyst.AnalyzerSdk.Messages;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.CodeGraph.Search;
using CSharpCodeAnalyst.Features.AdvancedSearch;
using CSharpCodeAnalyst.Features.Refactoring;
using CSharpCodeAnalyst.Shared.Messages;

namespace CodeParserTests.UnitTests.Search;

[TestFixture]
public class AdvancedSearchViewModelTests
{
    private static (AdvancedSearchViewModel ViewModel, MessageBus Bus, CodeGraph Graph) CreateSampleSearch()
    {
        var bus = new MessageBus();
        var refactoring = new RefactoringService(new RefactoringInteraction(), bus);
        var vm = new AdvancedSearchViewModel(bus, refactoring);

        var graph = new CodeGraph();
        var asm = AddElement(graph, "asm", CodeElementType.Assembly, "Shop", null);
        var billing = AddElement(graph, "nsBilling", CodeElementType.Namespace, "Billing", asm);
        var orderSvc = AddElement(graph, "clsOrder", CodeElementType.Class, "OrderService", billing);
        AddElement(graph, "mOrderCreate", CodeElementType.Method, "CreateOrder", orderSvc);
        var paymentSvc = AddElement(graph, "clsPayment", CodeElementType.Class, "PaymentService", billing);
        AddElement(graph, "mPay", CodeElementType.Method, "Charge", paymentSvc);

        var shipping = AddElement(graph, "nsShipping", CodeElementType.Namespace, "Shipping", asm);
        AddElement(graph, "clsShip", CodeElementType.Class, "ShippingWorker", shipping);

        refactoring.LoadCodeGraph(graph);
        vm.LoadCodeGraph(graph);
        return (vm, bus, graph);
    }

    private static CodeElement AddElement(
        CodeGraph graph,
        string id,
        CodeElementType type,
        string name,
        CodeElement? parent)
    {
        var fullName = parent == null ? name : $"{parent.FullName}.{name}";
        var element = new CodeElement(id, type, name, fullName, parent);
        parent?.Children.Add(element);
        graph.Nodes[id] = element;
        return element;
    }

    [Test]
    public void LoadCodeGraph_PopulatesSortedItemsAndHidesStatusBar()
    {
        var (vm, _, graph) = CreateSampleSearch();

        Assert.Multiple(() =>
        {
            Assert.That(vm.AllItems.Count, Is.EqualTo(graph.Nodes.Count));
            Assert.That(vm.FilteredItems.Count, Is.EqualTo(graph.Nodes.Count));
            Assert.That(vm.ShowStatusBar, Is.False);
            Assert.That(vm.HasSelection, Is.False);
            Assert.That(vm.AddSelectedToGraphCommand.CanExecute(null), Is.False);
            Assert.That(vm.AddSelectedToGraphCollapsedCommand.CanExecute(null), Is.False);
        });
    }

    [Test]
    public async Task SearchAndSelection_TracksVisibleAndHiddenSelectionCountsAndButtonLabel()
    {
        var (vm, _, _) = CreateSampleSearch();

        vm.SearchText = "Order type:class";
        await vm.ExecuteSearchAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.FilteredItems.Select(i => i.Name).ToList(), Is.EqualTo(new[] { "OrderService" }));
            Assert.That(vm.SearchStatusText, Is.EqualTo("1 match"));
            Assert.That(vm.ShowStatusBar, Is.True);
        });

        // Check OrderService.
        vm.FilteredItems[0].IsSelected = true;
        Assert.Multiple(() =>
        {
            Assert.That(vm.SelectedCount, Is.EqualTo(1));
            Assert.That(vm.HiddenSelectedCount, Is.EqualTo(0));
            Assert.That(vm.SearchStatusText, Is.EqualTo("1 match · 1 selected"));
            Assert.That(vm.AddSelectedButtonLabel, Does.Contain("(1)"));
            Assert.That(vm.AddSelectedToGraphCommand.CanExecute(null), Is.True);
        });

        // Switch search to Shipping -> OrderService is now a hidden checked item.
        vm.SearchText = "Shipping";
        await vm.ExecuteSearchAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.FilteredItems.Count, Is.EqualTo(2));
            Assert.That(vm.SelectedCount, Is.EqualTo(1));
            Assert.That(vm.HiddenSelectedCount, Is.EqualTo(1));
            Assert.That(vm.SearchStatusText, Is.EqualTo("2 matches · 1 selected (1 hidden)"));
        });

        // Also check ShippingWorker.
        var shipWorker = vm.FilteredItems.Single(i => i.Name == "ShippingWorker");
        shipWorker.IsSelected = true;

        Assert.Multiple(() =>
        {
            Assert.That(vm.SelectedCount, Is.EqualTo(2));
            Assert.That(vm.HiddenSelectedCount, Is.EqualTo(1));
            Assert.That(vm.SearchStatusText, Is.EqualTo("2 matches · 2 selected (1 hidden)"));
            Assert.That(vm.AddSelectedButtonLabel, Does.Contain("(2)"));
        });
    }

    [Test]
    public async Task ShowSelectedOnly_FiltersToCheckedItemsAndCombinesWithSearchText()
    {
        var (vm, _, _) = CreateSampleSearch();

        vm.AllItems.Single(i => i.Name == "OrderService").IsSelected = true;
        vm.AllItems.Single(i => i.Name == "ShippingWorker").IsSelected = true;

        vm.ShowSelectedOnly = true;
        await vm.ExecuteSearchAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.FilteredItems.Select(i => i.Name).ToList(), Is.EqualTo(new[] { "OrderService", "ShippingWorker" }));
            Assert.That(vm.SearchStatusText, Is.EqualTo("2 selected"));
            Assert.That(vm.ShowSelectedOnlyToggle, Is.True);
        });

        vm.SearchText = "Billing";
        await vm.ExecuteSearchAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.FilteredItems.Select(i => i.Name).ToList(), Is.EqualTo(new[] { "OrderService" }));
            Assert.That(vm.SearchStatusText, Is.EqualTo("1 match · 2 selected (1 hidden)"));
        });
    }

    [Test]
    public async Task ClearSearchAsync_ClearsTextRestoresAllItemsAndPreservesSelection()
    {
        var (vm, _, graph) = CreateSampleSearch();

        vm.SearchText = "Payment";
        await vm.ExecuteSearchAsync();
        vm.FilteredItems.Single(i => i.Name == "PaymentService").IsSelected = true;

        await vm.ClearSearchAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.SearchText, Is.Empty);
            Assert.That(vm.FilteredItems.Count, Is.EqualTo(graph.Nodes.Count));
            Assert.That(vm.SelectedCount, Is.EqualTo(1));
            Assert.That(vm.HiddenSelectedCount, Is.EqualTo(0));
            Assert.That(vm.SearchStatusText, Is.EqualTo("1 selected"));
        });
    }

    [Test]
    public async Task SelectAllDeselectAllAndDeselectAllEverywhere_UpdatesCountsAccurately()
    {
        var (vm, _, _) = CreateSampleSearch();

        vm.SearchText = "Shipping";
        await vm.ExecuteSearchAsync();
        vm.SelectAllCommand.Execute(null);
        Assert.That(vm.SelectedCount, Is.EqualTo(2));

        vm.SearchText = "Payment";
        await vm.ExecuteSearchAsync();
        vm.SelectAllCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(vm.SelectedCount, Is.EqualTo(4));
            Assert.That(vm.HiddenSelectedCount, Is.EqualTo(2));
        });

        // Deselect visible only leaves the 2 hidden Shipping items selected.
        vm.DeselectAllCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(vm.SelectedCount, Is.EqualTo(2));
            Assert.That(vm.HiddenSelectedCount, Is.EqualTo(2));
        });

        // Deselect everywhere clears hidden selections too.
        vm.DeselectAllEverywhereCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(vm.SelectedCount, Is.EqualTo(0));
            Assert.That(vm.HiddenSelectedCount, Is.EqualTo(0));
            Assert.That(vm.HasSelection, Is.False);
        });
    }

    [Test]
    public async Task AddSelectedCommands_PublishAllCheckedElementsIncludingHidden()
    {
        var (vm, bus, _) = CreateSampleSearch();
        AddNodeToGraphRequest? published = null;
        bus.Subscribe<AddNodeToGraphRequest>(req => published = req);

        vm.AllItems.Single(i => i.Name == "OrderService").IsSelected = true;
        vm.SearchText = "Shipping";
        await vm.ExecuteSearchAsync();
        vm.FilteredItems.Single(i => i.Name == "ShippingWorker").IsSelected = true;

        vm.AddSelectedToGraphCollapsedCommand.Execute(null);

        Assert.That(published, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(published!.AddCollapsed, Is.True);
            Assert.That(published.Nodes.Select(n => n.Name).ToList(), Is.EqualTo(new[] { "OrderService", "ShippingWorker" }));
        });
    }

    [Test]
    public void FindInTreeCommand_PublishesLocateInTreeRequest()
    {
        var (vm, bus, _) = CreateSampleSearch();
        string? locatedId = null;
        bus.Subscribe<LocateInTreeRequest>(req => locatedId = req.Id);

        var orderItem = vm.AllItems.Single(i => i.Name == "OrderService");
        Assert.That(vm.FindInTreeCommand.CanExecute(orderItem), Is.True);
        vm.FindInTreeCommand.Execute(orderItem);

        Assert.That(locatedId, Is.EqualTo("clsOrder"));
    }

    [Test]
    public void GetDraggableCodeElements_DragsAllCheckedWhenRowIsCheckedAndSingleRowWhenUnchecked()
    {
        var (vm, _, graph) = CreateSampleSearch();
        var orderItem = vm.AllItems.Single(i => i.Name == "OrderService");
        var paymentItem = vm.AllItems.Single(i => i.Name == "PaymentService");
        var shipElement = graph.Nodes["clsShip"];

        orderItem.IsSelected = true;
        paymentItem.IsSelected = true;

        // Dragging a checked row drags all checked items.
        var draggedChecked = vm.GetDraggableCodeElements(orderItem.CodeElement!);
        Assert.That(draggedChecked.Select(e => e.Name).ToList(), Is.EqualTo(new[] { "OrderService", "PaymentService" }));

        // Dragging an unchecked row drags only that single row.
        var draggedUnchecked = vm.GetDraggableCodeElements(shipElement);
        Assert.That(draggedUnchecked.Select(e => e.Name).ToList(), Is.EqualTo(new[] { "ShippingWorker" }));
    }

    [Test]
    public async Task HandleCodeGraphRefactored_RelationshipsDeleted_KeepsSelectionAndFilterUntouched()
    {
        var (vm, _, graph) = CreateSampleSearch();
        vm.SearchText = "Service type:class";
        await vm.ExecuteSearchAsync();
        vm.FilteredItems.Single(i => i.Name == "OrderService").IsSelected = true;

        vm.HandleCodeGraphRefactored(new RelationshipsDeleted(graph, []));

        Assert.Multiple(() =>
        {
            Assert.That(vm.SearchText, Is.EqualTo("Service type:class"));
            Assert.That(vm.FilteredItems.Select(i => i.Name).ToList(), Is.EqualTo(new[] { "OrderService", "PaymentService" }));
            Assert.That(vm.SelectedCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task HandleCodeGraphRefactored_DeleteAndCreate_DropsDeletedSelectionAndPreservesSurviving()
    {
        var (vm, _, graph) = CreateSampleSearch();
        vm.SearchText = "Service type:class";
        await vm.ExecuteSearchAsync();

        vm.FilteredItems.Single(i => i.Name == "OrderService").IsSelected = true;
        vm.FilteredItems.Single(i => i.Name == "PaymentService").IsSelected = true;
        Assert.That(vm.SelectedCount, Is.EqualTo(2));

        // Delete PaymentService -> selection drops to 1, OrderService stays selected.
        var deletedIds = graph.DeleteCodeElementAndAllChildren("clsPayment");
        vm.HandleCodeGraphRefactored(new CodeElementsDeleted(graph, "clsPayment", "nsBilling", deletedIds));

        Assert.Multiple(() =>
        {
            Assert.That(vm.FilteredItems.Select(i => i.Name).ToList(), Is.EqualTo(new[] { "OrderService" }));
            Assert.That(vm.SelectedCount, Is.EqualTo(1));
            Assert.That(vm.FilteredItems[0].IsSelected, Is.True);
        });

        // Add a new matching class -> appears in filtered list while OrderService stays selected.
        var newService = AddElement(graph, "clsAudit", CodeElementType.Class, "AuditService", graph.Nodes["nsBilling"]);
        vm.HandleCodeGraphRefactored(new CodeElementCreated(graph, newService));

        Assert.Multiple(() =>
        {
            Assert.That(vm.FilteredItems.Select(i => i.Name).ToList(), Is.EqualTo(new[] { "AuditService", "OrderService" }));
            Assert.That(vm.SelectedCount, Is.EqualTo(1));
            Assert.That(vm.FilteredItems.Single(i => i.Name == "OrderService").IsSelected, Is.True);
        });
    }

    [Test]
    public async Task NewSearch_SupersedesInFlightSearchAndCommitsOnlyLatest()
    {
        var (vm, _, _) = CreateSampleSearch();
        using var enteredFirst = new ManualResetEventSlim(false);
        using var releaseFirst = new ManualResetEventSlim(false);

        vm.ExpressionFactory = text => text == "slow"
            ? new BlockingExpression(enteredFirst, releaseFirst)
            : SearchExpressionFactory.CreateSearchExpression(text);

        vm.SearchText = "slow";
        var firstTask = vm.ExecuteSearchAsync();
        Assert.That(enteredFirst.Wait(TimeSpan.FromSeconds(5)), Is.True);

        vm.SearchText = "ShippingWorker";
        var secondTask = vm.ExecuteSearchAsync();
        await secondTask;

        releaseFirst.Set();
        await firstTask;

        Assert.That(vm.FilteredItems.Select(i => i.Name).ToList(), Is.EqualTo(new[] { "ShippingWorker" }));
    }

    private sealed class BlockingExpression(ManualResetEventSlim entered, ManualResetEventSlim release) : IExpression
    {
        public bool Evaluate(CodeElement? item)
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            return item?.Name == "OrderService";
        }
    }
}
