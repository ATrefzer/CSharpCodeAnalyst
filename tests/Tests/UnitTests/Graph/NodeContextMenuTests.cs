using System.Windows.Controls;
using CSharpCodeAnalyst.AnalyzerSdk.Messages;
using CSharpCodeAnalyst.CodeGraph.Exploration;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Configuration;
using CSharpCodeAnalyst.Features.Graph;
using CSharpCodeAnalyst.Features.Refactoring;
using CSharpCodeAnalyst.Features.WebGraph;
using CSharpCodeAnalyst.Resources;
using CSharpCodeAnalyst.Shared.Messages;

namespace CodeParserTests.UnitTests.Graph;

[TestFixture]
[Apartment(ApartmentState.STA)]
public class NodeContextMenuTests
{
    private static CodeGraph BuildSampleGraph(
        out CodeElement targetClass,
        out CodeElement creatorMethod,
        out CodeElement userMethod,
        out CodeElement derivedClass,
        out CodeElement recordType)
    {
        var graph = new CodeGraph();
        var asm = new CodeElement("asm", CodeElementType.Assembly, "App", "App", null);
        var ns = new CodeElement("ns", CodeElementType.Namespace, "App", "App", asm);
        asm.Children.Add(ns);

        targetClass = new CodeElement("target", CodeElementType.Class, "Order", "App.Order", ns);
        var factoryClass = new CodeElement("factory", CodeElementType.Class, "OrderFactory", "App.OrderFactory", ns);
        creatorMethod = new CodeElement("creator", CodeElementType.Method, "Create", "App.OrderFactory.Create", factoryClass);
        userMethod = new CodeElement("user", CodeElementType.Method, "Format", "App.OrderFactory.Format", factoryClass);
        derivedClass = new CodeElement("derived", CodeElementType.Class, "SpecialOrder", "App.SpecialOrder", ns);
        recordType = new CodeElement("record", CodeElementType.Record, "OrderDto", "App.OrderDto", ns);

        ns.Children.Add(targetClass);
        ns.Children.Add(factoryClass);
        ns.Children.Add(derivedClass);
        ns.Children.Add(recordType);
        factoryClass.Children.Add(creatorMethod);
        factoryClass.Children.Add(userMethod);

        foreach (var el in new[] { asm, ns, targetClass, factoryClass, creatorMethod, userMethod, derivedClass, recordType })
        {
            graph.Nodes[el.Id] = el;
        }

        creatorMethod.Relationships.Add(new Relationship(creatorMethod.Id, targetClass.Id, RelationshipType.Creates));
        userMethod.Relationships.Add(new Relationship(userMethod.Id, targetClass.Id, RelationshipType.Uses));
        derivedClass.Relationships.Add(new Relationship(derivedClass.Id, targetClass.Id, RelationshipType.Inherits));

        return graph;
    }

    private static (GraphViewModel ViewModel, GraphViewState State) CreateViewModel(CodeGraph fullGraph)
    {
        var state = new GraphViewState();
        var explorer = new CodeGraphExplorer();
        var bus = new MessageBus();
        var refactoring = new RefactoringService(new RefactoringInteraction(), bus);
        var vm = new GraphViewModel(state, explorer, bus, new AppSettings(), refactoring);
        vm.LoadCodeGraph(fullGraph);
        return (vm, state);
    }

    [Test]
    public void BuildForNode_RendersDynamicSubMenus_UpdatesCountsAfterAddingCreatesOnly()
    {
        var fullGraph = BuildSampleGraph(out var targetClass, out var creatorMethod, out var userMethod, out _, out _);
        var (vm, state) = CreateViewModel(fullGraph);
        vm.HandleAddNodeToGraphRequest(new AddNodeToGraphRequest([targetClass], false));

        var canvasTarget = state.CodeGraph.Nodes[targetClass.Id];
        var menuBefore = WebContextMenuFactory.BuildForNode(state.NodeCommands, canvasTarget);

        var incomingMenu = menuBefore.Items.OfType<MenuItem>()
            .Single(m => Equals(m.Header, Strings.IncomingRelationships_Menu));
        var incomingItems = incomingMenu.Items.OfType<MenuItem>().ToList();

        var allItem = incomingItems.Single(m => m.Header.ToString() == $"{Strings.AllDirectRelationships} (3)");
        var deepItem = incomingItems.Single(m => Equals(m.Header, Strings.AllDeepRelationships));
        var createsItem = incomingItems.Single(m => m.Header.ToString() == "Creates (1)");
        var usesItem = incomingItems.Single(m => m.Header.ToString() == "Uses (1)");
        var inheritsItem = incomingItems.Single(m => m.Header.ToString() == "Inherits (1)");

        Assert.Multiple(() =>
        {
            Assert.That(allItem.IsEnabled, Is.True);
            Assert.That(allItem.InputGestureText, Is.EqualTo("↓"));
            Assert.That(deepItem.InputGestureText, Is.EqualTo("PgDn"));
            Assert.That(createsItem.IsEnabled, Is.True);
            Assert.That(usesItem.IsEnabled, Is.True);
            Assert.That(inheritsItem.IsEnabled, Is.True);
            // Non-existent relationship types on this class must not appear.
            Assert.That(incomingItems.Any(m => m.Header.ToString()!.StartsWith("Calls (")), Is.False);
            Assert.That(incomingItems.Any(m => m.Header.ToString()!.StartsWith("Overrides (")), Is.False);
        });

        // Clicking "Creates (1)" adds only the creator method + Creates edge, not the Uses/Inherits neighbors.
        createsItem.RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));

        Assert.Multiple(() =>
        {
            Assert.That(state.CodeGraph.Nodes.ContainsKey(creatorMethod.Id), Is.True);
            Assert.That(state.CodeGraph.Nodes.ContainsKey(userMethod.Id), Is.False);
            Assert.That(state.CodeGraph.Nodes[creatorMethod.Id].Relationships.Select(r => r.Type),
                Is.EqualTo(new[] { RelationshipType.Creates }));
        });

        // Re-opening the menu shows Creates (0) disabled while Uses (1) and Inherits (1) remain enabled.
        var menuAfter = WebContextMenuFactory.BuildForNode(state.NodeCommands, state.CodeGraph.Nodes[targetClass.Id]);
        var incomingAfter = menuAfter.Items.OfType<MenuItem>()
            .Single(m => Equals(m.Header, Strings.IncomingRelationships_Menu))
            .Items.OfType<MenuItem>()
            .ToList();

        var createsAfter = incomingAfter.Single(m => m.Header.ToString() == "Creates (0)");
        var allAfter = incomingAfter.Single(m => m.Header.ToString() == $"{Strings.AllDirectRelationships} (2)");

        Assert.Multiple(() =>
        {
            Assert.That(createsAfter.IsEnabled, Is.False);
            Assert.That(allAfter.IsEnabled, Is.True);
        });
    }

    [Test]
    public void BuildForNode_OnMethod_OffersFindIncomingCallsWithTooltip_ThatAlsoFindsDeferredCallers()
    {
        var graph = new CodeGraph();
        var ns = new CodeElement("ns", CodeElementType.Namespace, "App", "App", null);
        var cls = new CodeElement("cls", CodeElementType.Class, "Service", "App.Service", ns);
        var target = new CodeElement("target", CodeElementType.Method, "Save", "App.Service.Save", cls);
        var caller = new CodeElement("caller", CodeElementType.Method, "Run", "App.Service.Run", cls);
        var commandOwner = new CodeElement("owner", CodeElementType.Method, "Init", "App.Service.Init", cls);
        ns.Children.Add(cls);
        cls.Children.Add(target);
        cls.Children.Add(caller);
        cls.Children.Add(commandOwner);
        foreach (var el in new[] { ns, cls, target, caller, commandOwner })
        {
            graph.Nodes[el.Id] = el;
        }

        caller.Relationships.Add(new Relationship(caller.Id, target.Id, RelationshipType.Calls));
        // new RelayCommand(Save): a deferred use that the strict "Calls" filter does not see.
        commandOwner.Relationships.Add(new Relationship(commandOwner.Id, target.Id, RelationshipType.Uses));

        var (vm, state) = CreateViewModel(graph);
        vm.HandleAddNodeToGraphRequest(new AddNodeToGraphRequest([target], false));

        var menu = WebContextMenuFactory.BuildForNode(state.NodeCommands, state.CodeGraph.Nodes[target.Id]);
        var incomingItems = menu.Items.OfType<MenuItem>()
            .Single(m => Equals(m.Header, Strings.IncomingRelationships_Menu))
            .Items.Cast<object>()
            .Select(item => item is MenuItem m ? m.Header.ToString() : "---")
            .ToList();
        var findIncomingCalls = menu.Items.OfType<MenuItem>()
            .Single(m => Equals(m.Header, Strings.IncomingRelationships_Menu))
            .Items.OfType<MenuItem>()
            .Single(m => Equals(m.Header, Strings.FindIncomingCalls));

        Assert.Multiple(() =>
        {
            Assert.That(incomingItems, Is.EqualTo(new[]
            {
                $"{Strings.AllDirectRelationships} (2)",
                Strings.AllDeepRelationships,
                "---",
                "Calls (1)",
                "Uses (1)",
                "---",
                Strings.FindIncomingCalls,
                Strings.FollowIncomingCalls,
                Strings.FindSpecializations
            }));
            Assert.That(findIncomingCalls.ToolTip, Is.EqualTo(Strings.FindIncomingCalls_Tooltip));
        });

        findIncomingCalls.RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));

        Assert.Multiple(() =>
        {
            Assert.That(state.CodeGraph.Nodes.ContainsKey(caller.Id), Is.True);
            Assert.That(state.CodeGraph.Nodes.ContainsKey(commandOwner.Id), Is.True);
        });
    }

    [Test]
    public void BuildForNode_KeepsFocusAndRemoveWithChildrenOnTopLevel_AndSupportsRecordInheritance()
    {
        var fullGraph = BuildSampleGraph(out _, out _, out _, out _, out var recordType);
        var (vm, state) = CreateViewModel(fullGraph);
        vm.HandleAddNodeToGraphRequest(new AddNodeToGraphRequest([recordType], false));

        var menu = WebContextMenuFactory.BuildForNode(state.NodeCommands, state.CodeGraph.Nodes[recordType.Id]);
        var layout = menu.Items
            .Cast<object>()
            .Select(item => item is MenuItem m ? m.Header.ToString() : "---")
            .ToList();

        Assert.That(layout, Is.EqualTo(new[]
        {
            Strings.ToggleFlag,
            "---",
            Strings.ExploreNeighbors,
            Strings.IncomingRelationships_Menu,
            Strings.OutgoingRelationships_Menu,
            Strings.FindInheritanceTree,
            "---",
            Strings.FocusOnIncomingDeep,
            Strings.FocusOnOutgoingDeep,
            "---",
            Strings.AddParent,
            Strings.AddDirectChildren,
            Strings.RemoveWithoutChildren,
            Strings.RemoveWithChildren,
            "---",
            Strings.PreviewCode,
            Strings.JumpToCode,
            Strings.FindInTree,
            Strings.CopyFullPathToClipboard
        }));
    }

    [Test]
    public void BuildForNode_CollapsesLeadingDuplicateAndTrailingSeparators_AndSkipsEmptySubMenus()
    {
        var element = new CodeElement("c", CodeElementType.Class, "C", "C", null);
        var commands = new List<ICodeElementContextCommand>
        {
            new SeparatorCommand(),
            new CodeElementContextCommand("First", _ => { }),
            new SeparatorCommand(),
            new SeparatorCommand(),
            new CodeElementSubMenuCommand("EmptySub", _ => []),
            new SeparatorCommand(),
            new CodeElementContextCommand("Second", _ => { }),
            new SeparatorCommand()
        };

        var menu = WebContextMenuFactory.BuildForNode(commands, element);

        Assert.Multiple(() =>
        {
            Assert.That(menu.Items.Count, Is.EqualTo(3));
            Assert.That(((MenuItem)menu.Items[0]).Header, Is.EqualTo("First"));
            Assert.That(menu.Items[1], Is.InstanceOf<Separator>());
            Assert.That(((MenuItem)menu.Items[2]).Header, Is.EqualTo("Second"));
        });
    }
}
