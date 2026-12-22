using CSharpCodeAnalyst.AnalyzerSdk.Messages;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.CodeGraph.Search;
using CSharpCodeAnalyst.Features.Refactoring;
using CSharpCodeAnalyst.Features.Tree;
using CSharpCodeAnalyst.Shared.Messages;

namespace CodeParserTests.UnitTests.Tree;

[TestFixture]
public class TreeViewModelTests
{
    private static (TreeViewModel ViewModel, MessageBus Bus, CodeGraph Graph) CreateSampleTree(TimeSpan? overlayDelay = null)
    {
        var bus = new MessageBus();
        var refactoring = new RefactoringService(new RefactoringInteraction(), bus);
        var vm = overlayDelay.HasValue
            ? new TreeViewModel(bus, refactoring, overlayDelay.Value)
            : new TreeViewModel(bus, refactoring);

        var graph = new CodeGraph();

        var asmB = AddElement(graph, "asmB", CodeElementType.Assembly, "BetaAsm", null);
        var asmA = AddElement(graph, "asmA", CodeElementType.Assembly, "AlphaAsm", null);
        var nsA = AddElement(graph, "nsA", CodeElementType.Namespace, "Core", asmA);
        var clsAlpha = AddElement(graph, "clsAlpha", CodeElementType.Class, "AlphaService", nsA);
        AddElement(graph, "mAlphaRun", CodeElementType.Method, "RunAlpha", clsAlpha);
        AddElement(graph, "mAlphaStop", CodeElementType.Method, "StopAlpha", clsAlpha);

        var clsBeta = AddElement(graph, "clsBeta", CodeElementType.Class, "BetaWorker", nsA);
        AddElement(graph, "mBetaWork", CodeElementType.Method, "DoWork", clsBeta);

        var extAsm = AddElement(graph, "extAsm", CodeElementType.Assembly, "System.Core", null, isExternal: true);
        var extCls = AddElement(graph, "extCls", CodeElementType.Class, "ExternalHelper", extAsm, isExternal: true);
        AddElement(graph, "extMethod", CodeElementType.Method, "ExtCall", extCls, isExternal: true);

        refactoring.LoadCodeGraph(graph);
        vm.LoadCodeGraph(graph);
        return (vm, bus, graph);
    }

    private static CodeElement AddElement(
        CodeGraph graph,
        string id,
        CodeElementType type,
        string name,
        CodeElement? parent,
        bool isExternal = false)
    {
        var fullName = parent == null ? name : $"{parent.FullName}.{name}";
        var element = new CodeElement(id, type, name, fullName, parent)
        {
            IsExternal = isExternal
        };
        parent?.Children.Add(element);
        graph.Nodes[id] = element;
        return element;
    }

    [Test]
    public void LoadCodeGraph_ShowsSortedCollapsedRootsAndExternalVirtualRoot()
    {
        var (vm, _, _) = CreateSampleTree();

        Assert.That(vm.VisibleItems.Select(i => i.Name).ToList(), Is.EqualTo(new[] { "AlphaAsm", "BetaAsm", "External" }));
        Assert.Multiple(() =>
        {
            Assert.That(vm.VisibleItems[0].Depth, Is.EqualTo(0));
            Assert.That(vm.VisibleItems[0].HasVisibleChildren, Is.True);
            Assert.That(vm.VisibleItems[0].IsExpanded, Is.False);
            Assert.That(vm.VisibleItems[1].HasVisibleChildren, Is.False);
            Assert.That(vm.VisibleItems[2].CodeElement, Is.Null);
            Assert.That(vm.VisibleItems[2].HasVisibleChildren, Is.True);
        });
    }

    [Test]
    public void ExpandAndCollapse_SplicesDescendantsAndMovesSelectionToCollapsedParent()
    {
        var (vm, _, _) = CreateSampleTree();

        var alphaAsm = vm.VisibleItems[0];
        alphaAsm.IsExpanded = true;
        Assert.That(vm.VisibleItems.Select(i => i.Name).ToList(), Is.EqualTo(new[] { "AlphaAsm", "Core", "BetaAsm", "External" }));

        var coreNs = vm.VisibleItems[1];
        Assert.That(coreNs.Depth, Is.EqualTo(1));
        Assert.That(coreNs.Indent.Left, Is.EqualTo(TreeItemViewModel.IndentPerLevel));

        coreNs.IsExpanded = true;
        Assert.That(
            vm.VisibleItems.Select(i => i.Name).ToList(),
            Is.EqualTo(new[] { "AlphaAsm", "Core", "AlphaService", "BetaWorker", "BetaAsm", "External" }));

        var alphaService = vm.VisibleItems[2];
        vm.SelectedItem = alphaService;

        // Collapsing ancestor removes all nested descendants and promotes selection to the collapsed parent.
        alphaAsm.IsExpanded = false;
        Assert.That(vm.VisibleItems.Select(i => i.Name).ToList(), Is.EqualTo(new[] { "AlphaAsm", "BetaAsm", "External" }));
        Assert.That(vm.SelectedItem, Is.SameAs(alphaAsm));

        // Re-expanding restores the already-expanded child branch.
        alphaAsm.IsExpanded = true;
        Assert.That(
            vm.VisibleItems.Select(i => i.Name).ToList(),
            Is.EqualTo(new[] { "AlphaAsm", "Core", "AlphaService", "BetaWorker", "BetaAsm", "External" }));
    }

    [Test]
    public void ExpandAndCollapseLargeSubtree_UsesBulkSpliceAndPreservesSelectionOutsideSubtree()
    {
        var bus = new MessageBus();
        var refactoring = new RefactoringService(new RefactoringInteraction(), bus);
        var vm = new TreeViewModel(bus, refactoring);

        var graph = new CodeGraph();
        var asm = AddElement(graph, "asm", CodeElementType.Assembly, "BigAsm", null);
        for (var i = 0; i < 120; i++)
        {
            AddElement(graph, $"c{i:D3}", CodeElementType.Class, $"Class{i:D3}", asm);
        }

        var otherAsm = AddElement(graph, "other", CodeElementType.Assembly, "ZetaAsm", null);
        _ = otherAsm;

        vm.LoadCodeGraph(graph);
        var bigAsmVm = vm.VisibleItems[0];
        var zetaAsmVm = vm.VisibleItems[1];
        vm.SelectedItem = zetaAsmVm;

        bigAsmVm.IsExpanded = true;
        Assert.That(vm.VisibleItems.Count, Is.EqualTo(122));
        Assert.That(vm.SelectedItem, Is.SameAs(zetaAsmVm));

        bigAsmVm.IsExpanded = false;
        Assert.That(vm.VisibleItems.Count, Is.EqualTo(2));
        Assert.That(vm.SelectedItem, Is.SameAs(zetaAsmVm));
    }

    [Test]
    public async Task Search_FiltersVisibleRowsExpandsAncestorsAndHighlightsMatches()
    {
        var (vm, _, _) = CreateSampleTree();

        vm.SearchText = "RunAlpha";
        await vm.ExecuteSearchAsync();

        Assert.That(
            vm.VisibleItems.Select(i => i.Name).ToList(),
            Is.EqualTo(new[] { "AlphaAsm", "Core", "AlphaService", "RunAlpha" }));

        Assert.Multiple(() =>
        {
            Assert.That(vm.VisibleItems[0].IsExpanded, Is.True);
            Assert.That(vm.VisibleItems[0].IsHighlighted, Is.False);
            Assert.That(vm.VisibleItems[2].HasVisibleChildren, Is.True);
            Assert.That(vm.VisibleItems[3].IsHighlighted, Is.True);
            Assert.That(vm.VisibleItems[3].HasVisibleChildren, Is.False);
            Assert.That(vm.IsSearching, Is.False);
        });
    }

    [Test]
    public async Task SearchWithExclusion_HidesMatchesWithTheExcludedName()
    {
        var (vm, _, _) = CreateSampleTree();

        vm.SearchText = "beta -asm";
        await vm.ExecuteSearchAsync();

        // "BetaAsm" is excluded. "AlphaAsm" is only shown as the ancestor of the match.
        Assert.Multiple(() =>
        {
            Assert.That(vm.VisibleItems.Select(i => i.Name), Is.EqualTo(new[] { "AlphaAsm", "Core", "BetaWorker" }));
            Assert.That(vm.VisibleItems.Where(i => i.IsHighlighted).Select(i => i.Name), Is.EqualTo(new[] { "BetaWorker" }));
        });
    }

    [Test]
    public async Task SearchWithExclusion_ChecksTheOwnNameAndNotThePath()
    {
        var (vm, _, _) = CreateSampleTree();

        vm.SearchText = "alpha -service";
        await vm.ExecuteSearchAsync();

        // The methods below "AlphaService" are not called "service" themselves, so they stay.
        Assert.Multiple(() =>
        {
            Assert.That(vm.VisibleItems.Select(i => i.Name),
                Is.EqualTo(new[] { "AlphaAsm", "Core", "AlphaService", "RunAlpha", "StopAlpha" }));
            Assert.That(vm.VisibleItems.Where(i => i.IsHighlighted).Select(i => i.Name),
                Is.EqualTo(new[] { "AlphaAsm", "RunAlpha", "StopAlpha" }));
        });
    }

    [Test]
    public async Task SearchMatchingParentOnly_HidesNonMatchingChildrenAndExpanderArrow()
    {
        var (vm, _, _) = CreateSampleTree();

        vm.SearchText = "BetaWorker";
        await vm.ExecuteSearchAsync();

        Assert.That(
            vm.VisibleItems.Select(i => i.Name).ToList(),
            Is.EqualTo(new[] { "AlphaAsm", "Core", "BetaWorker" }));

        var betaWorker = vm.VisibleItems[2];
        Assert.Multiple(() =>
        {
            Assert.That(betaWorker.IsHighlighted, Is.True);
            Assert.That(betaWorker.HasVisibleChildren, Is.False);
        });
    }

    [Test]
    public async Task ClearSearch_RestoresAllNodesClearsHighlightingAndPreservesExpansion()
    {
        var (vm, _, _) = CreateSampleTree();

        vm.SearchText = "RunAlpha";
        await vm.ExecuteSearchAsync();
        await vm.ClearSearchAsync();

        // AlphaAsm -> Core -> AlphaService stayed expanded, so all their children are now visible again.
        Assert.That(
            vm.VisibleItems.Select(i => i.Name).ToList(),
            Is.EqualTo(new[]
            {
                "AlphaAsm", "Core", "AlphaService", "RunAlpha", "StopAlpha", "BetaWorker", "BetaAsm", "External"
            }));

        Assert.That(vm.VisibleItems.Any(i => i.IsHighlighted), Is.False);
        var betaWorker = vm.VisibleItems.Single(i => i.Name == "BetaWorker");
        Assert.That(betaWorker.HasVisibleChildren, Is.True);
    }

    [Test]
    public async Task BangSearch_RestoresVisibilityKeepsHighlightingAndPublishesLocateRequest()
    {
        var (vm, bus, _) = CreateSampleTree();
        string? locatedId = null;
        bus.Subscribe<LocateInTreeRequest>(req => locatedId = req.Id);

        vm.SearchText = "RunAlpha";
        await vm.ExecuteSearchAsync();
        var runAlpha = vm.VisibleItems.Single(i => i.Name == "RunAlpha");
        vm.SelectedItem = runAlpha;

        vm.SearchText = "!";
        await vm.ExecuteSearchAsync();

        Assert.Multiple(() =>
        {
            Assert.That(runAlpha.IsHighlighted, Is.True);
            Assert.That(vm.VisibleItems.Any(i => i.Name == "BetaAsm"), Is.True);
            Assert.That(locatedId, Is.EqualTo("mAlphaRun"));
        });
    }

    [Test]
    public async Task SlowSearch_ShowsOverlayAndCancelLeavesPreviousViewCompletelyUntouched()
    {
        var (vm, _, _) = CreateSampleTree(overlayDelay: TimeSpan.FromMilliseconds(20));

        // Establish a known initial search state.
        vm.SearchText = "RunAlpha";
        await vm.ExecuteSearchAsync();
        var snapshotBefore = vm.VisibleItems.ToList();
        Assert.That(snapshotBefore.Select(i => i.Name).ToList(), Is.EqualTo(new[] { "AlphaAsm", "Core", "AlphaService", "RunAlpha" }));

        using var enteredSearch = new ManualResetEventSlim(false);
        using var allowFinish = new ManualResetEventSlim(false);
        using var overlayShown = new ManualResetEventSlim(false);

        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TreeViewModel.IsSearching) && vm.IsSearching)
            {
                overlayShown.Set();
            }
        };

        vm.ExpressionFactory = _ => new BlockingExpression(enteredSearch, allowFinish);
        vm.SearchText = "DoWork";

        var slowSearchTask = vm.ExecuteSearchAsync();

        Assert.That(enteredSearch.Wait(TimeSpan.FromSeconds(5)), Is.True, "Background search did not start.");
        Assert.That(overlayShown.Wait(TimeSpan.FromSeconds(5)), Is.True, "Progress overlay did not appear.");
        Assert.That(vm.IsSearching, Is.True);

        // Cancel while blocked in search.
        vm.CancelSearch();
        Assert.That(vm.IsSearching, Is.False);

        allowFinish.Set();
        await slowSearchTask;

        // Previous view and item states must remain completely intact.
        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSearching, Is.False);
            Assert.That(vm.VisibleItems.ToList(), Is.EqualTo(snapshotBefore));
            Assert.That(snapshotBefore[3].IsHighlighted, Is.True);
            Assert.That(vm.HasSearchStatus, Is.True);
            Assert.That(vm.SearchStatusText, Is.EqualTo("1 match"));
        });
    }

    [Test]
    public async Task SearchStatusText_ReportsZeroOneMultipleMatchesAndClearsOnReset()
    {
        var (vm, _, _) = CreateSampleTree();

        Assert.That(vm.HasSearchStatus, Is.False);
        Assert.That(vm.SearchStatusText, Is.Empty);

        vm.SearchText = "DoesNotExist";
        await vm.ExecuteSearchAsync();
        Assert.Multiple(() =>
        {
            Assert.That(vm.HasSearchStatus, Is.True);
            Assert.That(vm.SearchStatusText, Is.EqualTo("No matches"));
        });

        vm.SearchText = "RunAlpha";
        await vm.ExecuteSearchAsync();
        Assert.Multiple(() =>
        {
            Assert.That(vm.HasSearchStatus, Is.True);
            Assert.That(vm.SearchStatusText, Is.EqualTo("1 match"));
        });

        vm.SearchText = "Alpha";
        await vm.ExecuteSearchAsync();
        Assert.Multiple(() =>
        {
            // Matches AlphaAsm, AlphaService, RunAlpha, StopAlpha -> 4 matches.
            Assert.That(vm.HasSearchStatus, Is.True);
            Assert.That(vm.SearchStatusText, Is.EqualTo("4 matches"));
        });

        vm.SearchText = "!";
        await vm.ExecuteSearchAsync();
        Assert.That(vm.HasSearchStatus, Is.False);

        vm.SearchText = "Alpha";
        await vm.ExecuteSearchAsync();
        Assert.That(vm.HasSearchStatus, Is.True);

        await vm.ClearSearchAsync();
        Assert.That(vm.HasSearchStatus, Is.False);
        Assert.That(vm.SearchStatusText, Is.Empty);
    }

    [Test]
    public async Task NewSearch_SupersedesInFlightSearchAndCommitsOnlyLatest()
    {
        var (vm, _, _) = CreateSampleTree(overlayDelay: TimeSpan.FromMilliseconds(20));

        using var enteredFirst = new ManualResetEventSlim(false);
        using var releaseFirst = new ManualResetEventSlim(false);

        vm.ExpressionFactory = text => text == "slow"
            ? new BlockingExpression(enteredFirst, releaseFirst)
            : SearchExpressionFactory.CreateSearchExpression(text, SearchExpressionFactory.TextSearchField.Name);

        vm.SearchText = "slow";
        var firstTask = vm.ExecuteSearchAsync();
        Assert.That(enteredFirst.Wait(TimeSpan.FromSeconds(5)), Is.True);

        // Launch a second search before the first finishes.
        vm.SearchText = "DoWork";
        var secondTask = vm.ExecuteSearchAsync();
        await secondTask;

        releaseFirst.Set();
        await firstTask;

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSearching, Is.False);
            Assert.That(
                vm.VisibleItems.Select(i => i.Name).ToList(),
                Is.EqualTo(new[] { "AlphaAsm", "Core", "BetaWorker", "DoWork" }));
        });
    }

    [Test]
    public void ExpandParents_ExpandsExternalVirtualRootAndSelectsTarget()
    {
        var (vm, _, _) = CreateSampleTree();

        var target = vm.ExpandParents("extMethod");

        Assert.That(target, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(target!.Name, Is.EqualTo("ExtCall"));
            Assert.That(vm.SelectedItem, Is.SameAs(target));
            Assert.That(
                vm.VisibleItems.Select(i => i.Name).ToList(),
                Is.EqualTo(new[] { "AlphaAsm", "BetaAsm", "External", "System.Core", "ExternalHelper", "ExtCall" }));
        });
    }

    [Test]
    public void CollapseTree_CollapsesAllExpandedBranchesToVisibleRoots()
    {
        var (vm, _, _) = CreateSampleTree();
        vm.ExpandParents("mAlphaRun");
        Assert.That(vm.VisibleItems.Count, Is.GreaterThan(3));

        vm.CollapseTreeCommand.Execute(null);

        Assert.That(vm.VisibleItems.Select(i => i.Name).ToList(), Is.EqualTo(new[] { "AlphaAsm", "BetaAsm", "External" }));
    }

    [Test]
    public void HandleCodeGraphRefactored_AddAndDelete_UpdatesVisibleItemsAndHasVisibleChildren()
    {
        var (vm, _, graph) = CreateSampleTree();
        var betaAsm = graph.Nodes["asmB"];

        var newNs = AddElement(graph, "nsBeta", CodeElementType.Namespace, "NewNamespace", betaAsm);
        vm.HandleCodeGraphRefactored(new CodeElementCreated(graph, newNs));

        Assert.That(
            vm.VisibleItems.Select(i => i.Name).ToList(),
            Is.EqualTo(new[] { "AlphaAsm", "BetaAsm", "NewNamespace", "External" }));
        var betaAsmVm = vm.VisibleItems.Single(i => i.Name == "BetaAsm");
        Assert.That(betaAsmVm.HasVisibleChildren, Is.True);

        var newNsVm = vm.VisibleItems.Single(i => i.Name == "NewNamespace");
        vm.SelectedItem = newNsVm;

        var deletedIds = graph.DeleteCodeElementAndAllChildren("nsBeta");
        vm.HandleCodeGraphRefactored(new CodeElementsDeleted(graph, "nsBeta", "asmB", deletedIds));

        Assert.Multiple(() =>
        {
            Assert.That(vm.VisibleItems.Select(i => i.Name).ToList(), Is.EqualTo(new[] { "AlphaAsm", "BetaAsm", "External" }));
            Assert.That(betaAsmVm.HasVisibleChildren, Is.False);
            Assert.That(vm.SelectedItem, Is.Null);
        });
    }

    [Test]
    public void MultiSelect_AddToGraph_PublishesAllSelectedCodeElementsAndIgnoresVirtualRoot()
    {
        var (vm, bus, _) = CreateSampleTree();
        AddNodeToGraphRequest? published = null;
        bus.Subscribe<AddNodeToGraphRequest>(req => published = req);

        vm.ExpandParents("clsAlpha");
        var clsAlpha = vm.VisibleItems.Single(i => i.Name == "AlphaService");
        var clsBeta = vm.VisibleItems.Single(i => i.Name == "BetaWorker");
        var externalRoot = vm.VisibleItems.Single(i => i.Name == "External");

        vm.UpdateSelectedItems([clsAlpha, clsBeta, externalRoot]);

        Assert.That(vm.AddNodeToGraphCommand.CanExecute(null), Is.True);
        vm.AddNodeToGraphCommand.Execute(null);

        Assert.That(published, Is.Not.Null);
        Assert.That(published!.Nodes.Select(n => n.Id).ToList(), Is.EqualTo(new[] { "clsAlpha", "clsBeta" }));
    }

    [Test]
    public void MultiSelect_DisablesSingleItemCommands()
    {
        var (vm, _, graph) = CreateSampleTree();
        // Give clsAlpha a real file path so JumpToCodeCommand can be verified on single vs multi selection.
        var existingFile = typeof(TreeViewModelTests).Assembly.Location;
        graph.Nodes["clsAlpha"].SourceLocations.Add(new SourceLocation(existingFile, 1, 1));

        vm.ExpandParents("clsAlpha");
        var clsAlpha = vm.VisibleItems.Single(i => i.Name == "AlphaService");
        var clsBeta = vm.VisibleItems.Single(i => i.Name == "BetaWorker");

        // Single selection: all single-item commands are enabled.
        vm.UpdateSelectedItems([clsAlpha]);
        Assert.Multiple(() =>
        {
            Assert.That(vm.CreateCodeElementCommand.CanExecute(null), Is.True);
            Assert.That(vm.DeleteFromModelCommand.CanExecute(null), Is.True);
            Assert.That(vm.SetMovementTargetCommand.CanExecute(null), Is.True);
            Assert.That(vm.JumpToCodeCommand.CanExecute(null), Is.True);
        });

        // Multi-selection: single-item / destructive commands are disabled.
        vm.UpdateSelectedItems([clsAlpha, clsBeta]);
        Assert.Multiple(() =>
        {
            Assert.That(vm.CreateCodeElementCommand.CanExecute(null), Is.False);
            Assert.That(vm.DeleteFromModelCommand.CanExecute(null), Is.False);
            Assert.That(vm.SetMovementTargetCommand.CanExecute(null), Is.False);
            Assert.That(vm.JumpToCodeCommand.CanExecute(null), Is.False);
            Assert.That(vm.AddNodeToGraphCommand.CanExecute(null), Is.True);
            Assert.That(vm.CopyToClipboardCommand.CanExecute(null), Is.True);
        });
    }

    [Test]
    public void MultiSelect_MoveCommand_ValidatesWholeSelectionAndRejectsVirtualRootOrOverlap()
    {
        var (vm, _, graph) = CreateSampleTree();
        var betaAsm = graph.Nodes["asmB"];
        AddElement(graph, "nsTarget", CodeElementType.Namespace, "TargetNs", betaAsm);
        vm.LoadCodeGraph(graph);

        vm.ExpandParents("nsTarget");
        var nsTarget = vm.VisibleItems.Single(i => i.Name == "TargetNs");
        vm.UpdateSelectedItems([nsTarget]);
        vm.SetMovementTargetCommand.Execute(null);

        vm.ExpandParents("mAlphaRun");
        var clsAlpha = vm.VisibleItems.Single(i => i.Name == "AlphaService");
        var mAlphaRun = vm.VisibleItems.Single(i => i.Name == "RunAlpha");
        var clsBeta = vm.VisibleItems.Single(i => i.Name == "BetaWorker");
        var externalRoot = vm.VisibleItems.Single(i => i.Name == "External");

        // Two sibling classes can move together into TargetNs.
        vm.UpdateSelectedItems([clsAlpha, clsBeta]);
        Assert.That(vm.MoveCommand.CanExecute(null), Is.True);

        // Including the virtual External root disables Move.
        vm.UpdateSelectedItems([clsAlpha, externalRoot]);
        Assert.That(vm.MoveCommand.CanExecute(null), Is.False);

        // Including overlapping parent + child disables Move.
        vm.UpdateSelectedItems([clsAlpha, mAlphaRun]);
        Assert.That(vm.MoveCommand.CanExecute(null), Is.False);
    }

    [Test]
    public void MultiSelect_CopyToClipboard_JoinsSelectedFullNamesPerLine()
    {
        var (vm, _, _) = CreateSampleTree();
        vm.ExpandParents("clsAlpha");
        var clsAlpha = vm.VisibleItems.Single(i => i.Name == "AlphaService");
        var clsBeta = vm.VisibleItems.Single(i => i.Name == "BetaWorker");
        var externalRoot = vm.VisibleItems.Single(i => i.Name == "External");

        vm.UpdateSelectedItems([externalRoot]);
        Assert.That(vm.CopyToClipboardCommand.CanExecute(null), Is.False);
        Assert.That(vm.GetClipboardTextForSelection(), Is.Empty);

        vm.UpdateSelectedItems([clsAlpha, clsBeta]);
        Assert.That(vm.CopyToClipboardCommand.CanExecute(null), Is.True);
        Assert.That(
            vm.GetClipboardTextForSelection(),
            Is.EqualTo($"AlphaAsm.Core.AlphaService{Environment.NewLine}AlphaAsm.Core.BetaWorker"));
    }

    private sealed class BlockingExpression(ManualResetEventSlim entered, ManualResetEventSlim release) : IExpression
    {
        public bool Evaluate(CodeElement? item)
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            return item?.Name == "DoWork";
        }
    }
}
