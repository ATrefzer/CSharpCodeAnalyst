using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CSharpCodeAnalyst.AnalyzerSdk.Contracts;
using CSharpCodeAnalyst.AnalyzerSdk.Messages;
using CSharpCodeAnalyst.AnalyzerSdk.Wpf;
using CSharpCodeAnalyst.CodeGraph.Contracts;
using CSharpCodeAnalyst.CodeGraph.Exploration;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Configuration;
using CSharpCodeAnalyst.Features.Graph.Filtering;
using CSharpCodeAnalyst.Features.Graph.RenderOptions;
using CSharpCodeAnalyst.Features.Refactoring;
using CSharpCodeAnalyst.Resources;
using CSharpCodeAnalyst.Shared.Messages;
using CSharpCodeAnalyst.Shared.Services;
using CSharpCodeAnalyst.Shared.UI;

namespace CSharpCodeAnalyst.Features.Graph;

/// <summary>
///     Defines and handles the context menu commands for the graph viewer.
/// </summary>
internal sealed class GraphViewModel : INotifyPropertyChanged
{
    private const int UndoStackSize = 10;

    /// <summary>
    ///     Upper bound for the number of relationships in a path. Beyond this the connection is too
    ///     indirect to explain anything, and an unconnected selection would drag in half the graph.
    /// </summary>
    private const int MaxPathLength = 8;

    private readonly ICodeGraphExplorer _explorer;
    private readonly IPublisher _publisher;
    private readonly RefactoringService _refactoringService;
    private readonly AppSettings _settings;
    private readonly GraphViewState _state;
    private readonly LinkedList<GraphSession> _undoStack;
    private readonly ImageSource? _findSpecializationsIcon;
    private readonly ImageSource? _findAbstractionsIcon;
    private readonly ImageSource? _followIncomingCallsIcon;
    private readonly ImageSource? _incomingCallsIcon;

    private HighlightOption _selectedHighlightOption;
    private LayoutOption _selectedLayoutOption;

    internal GraphViewModel(GraphViewState state, ICodeGraphExplorer explorer, IPublisher publisher,
        AppSettings settings, RefactoringService refactoringService)
    {
        _undoStack = [];
        _state = state;
        _explorer = explorer;
        _publisher = publisher;
        _settings = settings;
        _refactoringService = refactoringService;

        HighlightOptions =
        [
            HighlightOption.Default,
            new HighlightOption(HighlightMode.OutgoingEdgesChildrenAndSelf, Strings.HighlightOutgoingEdges),
            new HighlightOption(HighlightMode.ShortestNonSelfCircuit, Strings.HighlightSelfCircuit)
        ];

        LayoutOptions =
        [
            LayoutOption.Default,
            new LayoutOption("dagre-tb", Strings.Layout_DagreTopBottom_Label),
            new LayoutOption("dagre-lr", Strings.Layout_DagreLeftRight_Label),
            new LayoutOption("elk-down", Strings.Layout_ElkDown_Label),
            new LayoutOption("elk-right", Strings.Layout_ElkRight_Label)
        ];

        // Set defaults
        _selectedHighlightOption = HighlightOptions[0];
        _selectedLayoutOption = LayoutOptions[0];

        var flag = IconLoader.LoadIcon("Resources/flag.png");
        var removeWithoutChildren = IconLoader.LoadIcon("Resources/remove_without_children_16.png");
        // Edge commands
        _state.AddCommand(new RelationshipContextCommand(string.Empty, Strings.ToggleFlag, ToggleEdgeFlag, icon: flag));
        _state.AddCommand(new RelationshipContextCommand(string.Empty, Strings.RemoveWithoutChildren, RemoveEdges, icon: removeWithoutChildren));
        _state.AddCommand(new RelationshipContextCommand(Strings.Refactor, Strings.Refactor_DeleteEdgeFromModel, DeleteEdgeFromModel));
        // Preview & jump to code: preview works even for bundled edges with multiple call sites,
        // while jump to code requires a single relationship with a single source location.
        _state.AddCommand(new RelationshipContextCommand(string.Empty, Strings.PreviewCode, PreviewCodeEdge, canEnable: CanPreviewCodeEdge));
        _state.AddCommand(new RelationshipContextCommand(string.Empty, Strings.JumpToCode, JumpToCodeEdge, canEnable: CanJumpToCodeEdge));


        // Static commands
        _state.AddCommand(new CodeElementContextCommand(Strings.Expand, Expand, CanExpand)
        {
            IsDoubleClickable = true,
            IsVisible = false
        });
        _state.AddCommand(new CodeElementContextCommand(Strings.Collapse, Collapse, CanCollapse)
        {
            IsDoubleClickable = true,
            IsVisible = false
        });



        var removeWithChildren = IconLoader.LoadIcon("Resources/remove_with_children_16.png");
        var findInTree = IconLoader.LoadIcon("Resources/find_in_tree_16.png");
        var addParent = IconLoader.LoadIcon("Resources/add_parent_16.png");
        var findInheritanceTree = IconLoader.LoadIcon("Resources/find_inheritance_tree_16.png");
        var incomingRelationships = IconLoader.LoadIcon("Resources/incoming_relationships_16.png");
        var outgoingRelationships = IconLoader.LoadIcon("Resources/outgoing_relationships_16.png");
        var exploreNeighbors = IconLoader.LoadIcon("Resources/explore_neighbors_16.png");
        var copyIcon = IconLoader.LoadIcon("Resources/copy_full_path_16.png");

        _findSpecializationsIcon = IconLoader.LoadIcon("Resources/find_specializations_16.png");
        _findAbstractionsIcon = IconLoader.LoadIcon("Resources/find_abstractions_16.png");
        _followIncomingCallsIcon = IconLoader.LoadIcon("Resources/follow_incoming_calls_16.png");
        _incomingCallsIcon = IconLoader.LoadIcon("Resources/incoming_calls_16.png");

        // Block 1: Flag
        _state.AddCommand(new CodeElementContextCommand(Strings.ToggleFlag, ToggleNodeFlag, icon: flag));

        // Block 2: Relationship exploration (additive)
        _state.AddCommand(new SeparatorCommand());
        _state.AddCommand(new CodeElementContextCommand(Strings.ExploreNeighbors,
            ExploreNeighbors, icon: exploreNeighbors));
        _state.AddCommand(new CodeElementSubMenuCommand(Strings.IncomingRelationships_Menu,
            BuildIncomingMenuCommands, icon: incomingRelationships));
        _state.AddCommand(new CodeElementSubMenuCommand(Strings.OutgoingRelationships_Menu,
            BuildOutgoingMenuCommands, icon: outgoingRelationships));

        HashSet<CodeElementType> inheritanceTypes =
            [CodeElementType.Class, CodeElementType.Interface, CodeElementType.Struct, CodeElementType.Record];
        foreach (var elementType in inheritanceTypes)
        {
            _state.AddCommand(new CodeElementContextCommand(Strings.FindInheritanceTree, elementType,
                FindInheritanceTree, findInheritanceTree));
        }

        // Block 3: Focus (reductive)
        _state.AddCommand(new SeparatorCommand());
        _state.AddCommand(new CodeElementContextCommand(Strings.FocusOnIncomingDeep, FocusOnIncomingDeep));
        _state.AddCommand(new CodeElementContextCommand(Strings.FocusOnOutgoingDeep, FocusOnOutgoingDeep));

        // Block 4: Canvas structure (add & remove)
        _state.AddCommand(new SeparatorCommand());
        _state.AddCommand(new CodeElementContextCommand(Strings.AddParent, OnAddParent, icon: addParent));

        // Add direct children: offered on any type (class, struct, record, interface, enum, ...).
        // Opens a small multi-select dialog listing the type's direct members so the user can pull
        // selected ones onto the canvas without dragging them individually from the tree.
        _state.AddCommand(new CodeElementContextCommand(Strings.AddDirectChildren, OnAddDirectChildren,
            e => e.IsType()));
        _state.AddCommand(new CodeElementContextCommand(Strings.RemoveWithoutChildren, RemoveWithoutChildren, icon: removeWithoutChildren));
        _state.AddCommand(new CodeElementContextCommand(Strings.RemoveWithChildren, RemoveWithChildren, icon: removeWithChildren));

        // Block 5: Code inspection & navigation
        _state.AddCommand(new SeparatorCommand());
        // Preview & jump to code: preview works for any element with at least one source location,
        // jump to code requires exactly one source location.
        _state.AddCommand(new CodeElementContextCommand(Strings.PreviewCode, PreviewCode, canEnable: CanPreviewCode));
        _state.AddCommand(new CodeElementContextCommand(Strings.JumpToCode, JumpToCode, canEnable: CanJumpToCode));
        _state.AddCommand(new CodeElementContextCommand(Strings.FindInTree, FindInTreeRequest, icon: findInTree));
        _state.AddCommand(new CodeElementContextCommand(Strings.CopyFullPathToClipboard,
            OnCopyToClipboard, icon: copyIcon));




        UndoCommand = new WpfCommand(Undo);
        OpenGraphHideDialogCommand = new WpfCommand(OpenGraphHideDialog);

        // Toolbar
        CompleteToContainingTypesCommand = new WpfCommand(OnCompleteToContainingTypes);
        CompleteRelationshipsCommand = new WpfCommand(OnCompleteRelationships);
        CompleteRelationshipsDeepCommand = new WpfCommand(OnCompleteRelationshipsDeep);
        ClearAllFlagsCommand = new WpfCommand(OnClearAllFlags);
        FocusOnSelectedCommand = new WpfCommand(OnFocusOnSelected);
        ExpandEverythingCommand = new WpfCommand(OnExpandEverything);
        CollapseEverythingCommand = new WpfCommand(OnCollapseEverything);
        RemoveSelectedCommand = new WpfCommand(OnRemoveSelectedWithChildren);
        AddParentsCommand = new WpfCommand(OnAddParents);
        FindPathsBetweenSelectedCommand = new WpfCommand(OnFindPathsBetweenSelected, CanFindPathsBetweenSelected);

        // Selection changes come from the web view, not WPF input events, so WpfCommand's
        // CommandManager.RequerySuggested would not otherwise re-evaluate CanExecute predicates that
        // depend on the selection - FindPathsBetweenSelectedCommand does.
        _state.SelectionChanged += () =>
        {
            WpfCommand.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(CanvasStatusText));
        };

        _state.Changed += NotifyStatusChanged;

        // Global commands, moved to toolbar
        // _state.AddGlobalCommand(new GlobalCommand(Strings.CompleteRelationships, CompleteRelationships));
        // _state.AddGlobalCommand(new GlobalCommand(Strings.CompleteToTypes, CompleteToTypes));
        // _state.AddGlobalCommand(new GlobalCommand(Strings.SelectedFocus, Focus, CanHandleIfSelectedElements));
        // _state.AddGlobalCommand(new GlobalCommand(Strings.ClearAllFlags, ClearAllFlags));
        // _state.AddGlobalCommand(new GlobalCommand(Strings.ExpandEverything, ExpandEverything));
        //_state.AddGlobalCommand(new GlobalCommand(Strings.SelectedRemoveWithChildren, OnRemoveSelectedWithChildren, CanHandleIfSelectedElements, null, Key.Delete));
    }

    public ICommand CompleteToContainingTypesCommand { get; set; }
    public ICommand CompleteRelationshipsCommand { get; set; }
    public ICommand CompleteRelationshipsDeepCommand { get; set; }
    public ICommand FindPathsBetweenSelectedCommand { get; }
    public ICommand UndoCommand { get; }
    public ICommand OpenGraphHideDialogCommand { get; }
    public ICommand ClearAllFlagsCommand { get; }
    public ICommand FocusOnSelectedCommand { get; }
    public ICommand ExpandEverythingCommand { get; }
    public ICommand RemoveSelectedCommand { get; }
    public ICommand CollapseEverythingCommand { get; }

    public ObservableCollection<HighlightOption> HighlightOptions { get; }

    public ObservableCollection<LayoutOption> LayoutOptions { get; }



    public bool ShowFlatGraph
    {
        get;
        set
        {
            if (value == field)
            {
                return;
            }

            field = value;
            _state.SetShowFlat(value);
            OnPropertyChanged(nameof(ShowFlatGraph));
        }
    }


    public bool ShowDataFlow
    {
        get;
        set
        {
            if (value == field)
            {
                return;
            }

            field = value;
            _state.SetShowInformationFlow(value);
            OnPropertyChanged(nameof(ShowDataFlow));
        }
    }

    public bool ShowMissingEdges
    {
        get;
        set
        {
            if (value == field)
            {
                return;
            }

            field = value;
            _state.SetShowMissingEdges(value);
            OnPropertyChanged(nameof(ShowMissingEdges));
        }
    }

    public HighlightOption SelectedHighlightOption
    {
        get => _selectedHighlightOption;
        set
        {
            if (_selectedHighlightOption == value)
            {
                return;
            }

            _selectedHighlightOption = value;
            _state.SetHighlightMode(value.Mode);
            OnPropertyChanged(nameof(SelectedHighlightOption));
        }
    }

    public LayoutOption SelectedLayoutOption
    {
        get => _selectedLayoutOption;
        set
        {
            if (_selectedLayoutOption == value)
            {
                return;
            }

            _selectedLayoutOption = value;
            _state.SetLayout(value.Name);
            OnPropertyChanged(nameof(SelectedLayoutOption));
        }
    }

    public ICommand AddParentsCommand { get; }

    public bool IsHideFilterActive => _state.HideFilter.IsActive();

    public int ActiveHideFilterCount =>
        _state.HideFilter.HiddenElementTypes.Count + _state.HideFilter.HiddenRelationshipTypes.Count;

    public string HideFilterStatusText =>
        IsHideFilterActive
            ? string.Format(Strings.StatusBar_HideFilter_Active, ActiveHideFilterCount)
            : Strings.StatusBar_HideFilter_Off;

    public string HideFilterStatusTooltip => BuildHideFilterTooltip();

    public string CanvasStatusText => BuildCanvasStatusText();

    public event PropertyChangedEventHandler? PropertyChanged;

    private void NotifyStatusChanged()
    {
        OnPropertyChanged(nameof(IsHideFilterActive));
        OnPropertyChanged(nameof(ActiveHideFilterCount));
        OnPropertyChanged(nameof(HideFilterStatusText));
        OnPropertyChanged(nameof(HideFilterStatusTooltip));
        OnPropertyChanged(nameof(CanvasStatusText));
    }

    private string BuildHideFilterTooltip()
    {
        var filter = _state.HideFilter;
        if (!filter.IsActive())
        {
            return Strings.StatusBar_HideFilter_OffTooltip;
        }

        var lines = new List<string>(3);
        if (filter.HiddenElementTypes.Count > 0)
        {
            var elements = string.Join(", ", filter.HiddenElementTypes.Select(t => t.ToString()).OrderBy(s => s));
            lines.Add(string.Format(Strings.StatusBar_HideFilter_HiddenElements, elements));
        }

        if (filter.HiddenRelationshipTypes.Count > 0)
        {
            var rels = string.Join(", ", filter.HiddenRelationshipTypes.Select(t => t.ToString()).OrderBy(s => s));
            lines.Add(string.Format(Strings.StatusBar_HideFilter_HiddenRelationships, rels));
        }

        lines.Add(Strings.StatusBar_HideFilter_ClickHint);
        return string.Join(Environment.NewLine, lines);
    }

    private string BuildCanvasStatusText()
    {
        var nodeCount = _state.CodeGraph.Nodes.Count;
        if (nodeCount == 0)
        {
            return Strings.StatusBar_CanvasEmpty;
        }

        var edgeCount = 0;
        foreach (var node in _state.CodeGraph.Nodes.Values)
        {
            edgeCount += node.Relationships.Count;
        }

        var selectedCount = _state.SelectedIds.Count;
        return selectedCount > 0
            ? string.Format(Strings.StatusBar_CanvasSummaryWithSelection, nodeCount.ToString("N0"), edgeCount.ToString("N0"), selectedCount.ToString("N0"))
            : string.Format(Strings.StatusBar_CanvasSummary, nodeCount.ToString("N0"), edgeCount.ToString("N0"));
    }



    private void DeleteEdgeFromModel(string sourceId, string targetId, List<Relationship> relationships)
    {
        _refactoringService.DeleteRelationships(relationships);
    }

    private void OnExpandEverything()
    {
        PushUndo();

        var session = _state.GetSession();
        var graph = _state.CodeGraph;
        var state = session.PresentationState;

        // Create a new presentation state with no collapsed nodes
        state.NodeIdToCollapsed.Clear();

        _state.LoadSession(graph, state);
    }

    private void OnCollapseEverything()
    {
        PushUndo();

        var session = _state.GetSession();
        var graph = _state.CodeGraph;
        var state = session.PresentationState;

        // Create a new presentation state with all collapsed nodes

        foreach (var nodeId in graph.Nodes.Keys)
        {
            if (graph.Nodes[nodeId].Children.Any())
            {
                state.SetCollapsedState(nodeId, true);
            }
        }

        _state.LoadSession(graph, state);
    }

    private void OnFocusOnSelected()
    {
        var selectedElementIds = _state.SelectedIds;
        if (!selectedElementIds.Any())
        {
            return;
        }

        // We want to include all children of the collapsed code elements
        // and keep also the presentation state. Just less information

        PushUndo();

        var session = _state.GetSession();
        var graph = _state.CodeGraph;

        var idsToKeep = new HashSet<string>();

        // All children of the current graph.
        foreach (var elementId in selectedElementIds)
        {
            var children = graph.Nodes[elementId].GetChildrenIncludingSelf();
            idsToKeep.UnionWith(children);
        }

        // Include only relationships to code elements in the subgraph
        var newGraph = graph.Clone(d => idsToKeep.Contains(d.TargetId), idsToKeep);

        // Cleanup unused states
        var idsToRemove = graph.Nodes.Keys.Except(idsToKeep).ToHashSet();

        var presentationState = session.PresentationState.Clone();
        presentationState.RemoveStates(idsToRemove);

        _state.LoadSession(newGraph, presentationState);
    }

    private void OnClearAllFlags()
    {
        _state.ClearAllFlags();
    }

    private void OnCompleteRelationships()
    {
        var ids = GetSelectionOrAllPresentIds();
        var relationships = _explorer.FindAllRelationships(ids);

        AddToGraph([], relationships);
    }

    /// <summary>
    ///     Deep variant of <see cref="OnCompleteRelationships" />: also expands into the descendants of
    ///     the given roots, so relationships between not-yet-shown children (e.g. two methods of two
    ///     selected classes that call each other) are found and both the relationships and the newly
    ///     discovered elements are added. Newly discovered elements are added collapsed, so a deep
    ///     completion on a large selection does not blow up the canvas.
    /// </summary>
    private void OnCompleteRelationshipsDeep()
    {
        var ids = GetSelectionOrAllPresentIds();
        var result = _explorer.FindAllRelationshipsDeep(ids);
        AddToGraph(result.Elements, result.Relationships, true);
    }

    /// <summary>
    ///     Adds the shortest dependency paths between the selected elements, together with the
    ///     connecting elements that are not on the canvas yet. Where the "complete relationships"
    ///     commands only draw the edges between what is already selected, this answers "what lies
    ///     between these two?".
    ///     Unlike its toolbar neighbours it deliberately has no "act on everything shown" fallback:
    ///     paths are only meaningful between endpoints the user picked on purpose.
    /// </summary>
    private void OnFindPathsBetweenSelected()
    {
        var ids = _state.SelectedIds.ToHashSet();
        var result = _explorer.FindPathsBetween(ids, MaxPathLength);

        if (result.Elements.Count == 0)
        {
            ToastManager.ShowInfo(Strings.Message_NoPathFound, 3000);
            return;
        }

        AddToGraph(result.Elements, result.Relationships, true);
    }

    private bool CanFindPathsBetweenSelected()
    {
        return _state.SelectedIds.Count >= 2;
    }

    /// <summary>
    ///     The selected elements, or (if nothing is selected) every element currently present on the
    ///     canvas - so these commands act on "everything shown" by default and narrow to the selection
    ///     once the user picks specific elements.
    /// </summary>
    private HashSet<string> GetSelectionOrAllPresentIds()
    {
        return _state.SelectedIds.Count > 0
            ? _state.SelectedIds.ToHashSet()
            : _state.CodeGraph.Nodes.Keys.ToHashSet();
    }

    private void OnCompleteToContainingTypes()
    {
        var viewerGraph = _state.CodeGraph;
        var ids = viewerGraph.Nodes.Keys.ToHashSet();
        var result = _explorer.FindMissingTypesForLonelyTypeMembers(ids);
        AddToGraph(result.Elements, []);
    }

    private void ToggleNodeFlag(CodeElement codeElement)
    {
        _state.ToggleFlag(codeElement.Id);
    }

    private void ToggleEdgeFlag(string sourceId, string targetId, List<Relationship> relationships)
    {
        if (relationships.Count == 0)
        {
            return;
        }

        _state.ToggleFlag(sourceId, targetId);
    }

    // Jump to code: only offered when there is exactly one source location (so it is hidden
    // on namespaces, multi-location elements and bundled edges).
    private static bool CanPreviewCode(CodeElement element)
    {
        return SourceLocationNavigator.CanPreview(element);
    }

    private void PreviewCode(CodeElement element)
    {
        if (SourceLocationNavigator.CanPreview(element))
        {
            _publisher.Publish(new PreviewCodeRequest($"{element.ElementType}: {element.Name}", element.SourceLocations));
        }
    }

    private static bool CanPreviewCodeEdge(List<Relationship> relationships)
    {
        return SourceLocationNavigator.CanPreview(relationships);
    }

    private void PreviewCodeEdge(string sourceId, string targetId, List<Relationship> relationships)
    {
        var locations = relationships.SelectMany(r => r.SourceLocations).ToList();
        if (locations.Count == 0)
        {
            return;
        }

        var sourceName = _state.CodeGraph.TryGetCodeElement(sourceId)?.Name ?? sourceId;
        var targetName = _state.CodeGraph.TryGetCodeElement(targetId)?.Name ?? targetId;
        _publisher.Publish(new PreviewCodeRequest($"{sourceName} → {targetName}", locations));
    }

    private static bool CanJumpToCode(CodeElement element)
    {
        return SourceLocationNavigator.CanJump(element);
    }

    private static void JumpToCode(CodeElement element)
    {
        SourceLocationNavigator.JumpTo(element);
    }

    private static bool CanJumpToCodeEdge(List<Relationship> relationships)
    {
        return SourceLocationNavigator.CanJump(relationships);
    }

    private static void JumpToCodeEdge(string sourceId, string targetId, List<Relationship> relationships)
    {
        SourceLocationNavigator.JumpTo(relationships);
    }

    private static void OnCopyToClipboard(CodeElement element)
    {
        var text = element?.FullName;
        if (text != null)
        {
            Clipboard.SetText(text);
        }
    }

    private void RemoveEdges(string sourceId, string targetId, List<Relationship> relationships)
    {
        PushUndo();
        _state.RemoveRelationships(relationships);
    }

    private void OnRemoveSelectedWithChildren()
    {
        var selectedElementIds = _state.SelectedIds;
        if (!selectedElementIds.Any())
        {
            return;
        }

        PushUndo();


        var graph = _state.CodeGraph;
        var idsToRemove = new HashSet<string>();

        // Include children      
        foreach (var elementId in selectedElementIds)
        {
            var children = graph.Nodes[elementId].GetChildrenIncludingSelf();
            idsToRemove.UnionWith(children);
        }

        _state.RemoveElements(idsToRemove);
    }

    private bool CanCollapse(CodeElement codeElement)
    {
        return !_state.IsCollapsed(codeElement.Id) &&
               codeElement.Children.Any();
    }

    private void Collapse(CodeElement codeElement)
    {
        PushUndo();
        _state.Collapse(codeElement.Id);
    }

    private bool CanExpand(CodeElement codeElement)
    {
        return _state.IsCollapsed(codeElement.Id) &&
               codeElement.Children.Any();
    }

    private void Expand(CodeElement codeElement)
    {
        PushUndo();
        _state.Expand(codeElement.Id);
    }

    private void OnAddParent(CodeElement codeElement)
    {
        AddParents([codeElement.Id]);
    }

    /// <summary>
    ///     Opens a dialog listing the direct children of the given type (from the full code graph,
    ///     not just those already on the canvas) and adds the selected ones. The path is implicit:
    ///     the children are added under the type the menu was invoked on. Cancel adds nothing.
    /// </summary>
    private void OnAddDirectChildren(CodeElement codeElement)
    {
        // Use the full-graph element so we offer every direct child, not only the ones that
        // happen to be on the canvas already.
        var fullElement = _explorer.GetElements([codeElement.Id]).FirstOrDefault();
        if (fullElement is null)
        {
            return;
        }

        var children = fullElement.Children
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (children.Count == 0)
        {
            return;
        }

        var viewModel = new AddChildrenDialogViewModel(children);
        var dialog = new AddChildrenDialog(viewModel)
        {
            Owner = Application.Current.MainWindow
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var selected = viewModel.SelectedElements;
        if (selected.Count == 0)
        {
            return;
        }

        // Adding an element already present is a no-op, so no need to filter the selection.
        AddToGraph(selected, [], focusId: codeElement.Id);

        // The type may be collapsed; expand it so the children we just added become visible.
        // Both changes coalesce into a single (debounced) render, so the focus hint survives.
        _state.Expand(codeElement.Id);
    }

    private void OnAddParents()
    {
        var elementIds = _state.SelectedIds.ToList();

        if (!elementIds.Any())
        {
            elementIds = _state.CodeGraph.GetRoots().Select(r => r.Id).ToList();
        }

        if (elementIds.Any())
        {
            AddParents(elementIds);
        }
    }

    private void AddParents(List<string> ids)
    {
        // We do not know the original graph.
        var result = _explorer.FindParents(ids);

        // Avoid flickering if parent is already part of the canvas.
        var newParents = result.Elements.Where(e => !_state.CodeGraph.Nodes.ContainsKey(e.Id));
        var focusId = ids.Count == 1 ? ids[0] : null;
        AddToGraph(newParents, [], focusId: focusId);
    }

    private void FindInTreeRequest(CodeElement codeElement)
    {
        _publisher.Publish(new LocateInTreeRequest(codeElement.Id));
    }

    private void RemoveWithoutChildren(CodeElement element)
    {
        PushUndo();
        _state.RemoveElements([element.Id]);
    }

    private void RemoveWithChildren(CodeElement element)
    {
        PushUndo();
        var graph = _state.CodeGraph;
        var idsToRemove = graph.Nodes[element.Id].GetChildrenIncludingSelf();
        _state.RemoveElements(idsToRemove);
    }

    private void PushUndo()
    {
        if (_undoStack.Count >= UndoStackSize)
        {
            // Make space
            _undoStack.RemoveLast();
        }

        var session = _state.GetSession();
        _undoStack.AddFirst(session);
    }

    private void Undo()
    {
        if (!_undoStack.Any())
        {
            MessageBox.Show(Strings.NothingToUndo_Message, Strings.NothingToUndo_Title, MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var state = _undoStack.First();
        _undoStack.RemoveFirst();

        // Restore code elements. We only save the ids in the persistence.
        var elements = _explorer.GetElements(state.CodeElementIds);

        // No undo stack operations while restoring the session; keep view positions incremental.
        _state.LoadSession(elements, state.Relationships, state.PresentationState, resetLayout: false);
    }

    private IReadOnlyList<ICodeElementContextCommand> BuildIncomingMenuCommands(CodeElement element)
    {
        var summary = _explorer.SummarizeIncomingRelationships(_state.CodeGraph, element.Id);

        var items = new List<ICodeElementContextCommand>
        {
            new CodeElementContextCommand(
                $"{Strings.AllDirectRelationships} ({summary.Missing})",
                FindAllIncomingRelationships,
                canEnable: _ => summary.Missing > 0,
                inputGestureText: "↓"),
            new CodeElementContextCommand(
                Strings.AllDeepRelationships,
                FindAllIncomingRelationshipsDeep,
                inputGestureText: "PgDn")
        };

        if (summary.ByType.Count > 0)
        {
            items.Add(new SeparatorCommand());
            foreach (var entry in summary.ByType)
            {
                var relType = entry.Type;
                var missing = entry.Missing;
                items.Add(new CodeElementContextCommand(
                    $"{relType} ({missing})",
                    e => FindIncomingRelationshipsByType(e, relType),
                    canEnable: _ => missing > 0));
            }
        }

        // Semantic searches. Unlike the strict per-type filters above, they interpret the graph
        // (deferred uses, abstractions, events). The menu factory drops a separator that ends
        // up with nothing after it.
        items.Add(new SeparatorCommand());

        if (SupportsFindIncomingCalls(element))
        {
            items.Add(new CodeElementContextCommand(
                Strings.FindIncomingCalls,
                FindIncomingCalls,
                icon: _incomingCallsIcon)
            {
                ToolTip = Strings.FindIncomingCalls_Tooltip
            });
        }

        if (IsCallable(element))
        {
            items.Add(new CodeElementContextCommand(
                Strings.FollowIncomingCalls,
                FollowIncomingCallsRecursive,
                icon: _followIncomingCallsIcon)
            {
                ToolTip = Strings.FollowIncomingCalls_Tooltip
            });
        }

        if (SupportsSpecializationsAndAbstractions(element))
        {
            items.Add(new CodeElementContextCommand(
                Strings.FindSpecializations,
                FindSpecializations,
                icon: _findSpecializationsIcon));
        }

        return items;
    }

    private IReadOnlyList<ICodeElementContextCommand> BuildOutgoingMenuCommands(CodeElement element)
    {
        var summary = _explorer.SummarizeOutgoingRelationships(_state.CodeGraph, element.Id);

        var items = new List<ICodeElementContextCommand>
        {
            new CodeElementContextCommand(
                $"{Strings.AllDirectRelationships} ({summary.Missing})",
                FindAllOutgoingRelationships,
                canEnable: _ => summary.Missing > 0,
                inputGestureText: "↑"),
            new CodeElementContextCommand(
                Strings.AllDeepRelationships,
                FindAllOutgoingRelationshipsDeep,
                inputGestureText: "PgUp")
        };

        if (summary.ByType.Count > 0)
        {
            items.Add(new SeparatorCommand());
            foreach (var entry in summary.ByType)
            {
                var relType = entry.Type;
                var missing = entry.Missing;
                items.Add(new CodeElementContextCommand(
                    $"{relType} ({missing})",
                    e => FindOutgoingRelationshipsByType(e, relType),
                    canEnable: _ => missing > 0));
            }
        }

        if (SupportsSpecializationsAndAbstractions(element))
        {
            items.Add(new SeparatorCommand());
            items.Add(new CodeElementContextCommand(
                Strings.FindAbstractions,
                FindAbstractions,
                icon: _findAbstractionsIcon));
        }

        return items;
    }

    private void FindIncomingRelationshipsByType(CodeElement element, RelationshipType type)
    {
        var allowed = new HashSet<RelationshipType> { type };
        var result = _explorer.FindIncomingRelationships(element.Id, allowed);
        if (result.Relationships.Count == 0)
        {
            return;
        }

        AddToGraph(result.Elements, result.Relationships, focusId: element.Id);
    }

    private void FindOutgoingRelationshipsByType(CodeElement element, RelationshipType type)
    {
        var allowed = new HashSet<RelationshipType> { type };
        var result = _explorer.FindOutgoingRelationships(element.Id, allowed);
        if (result.Relationships.Count == 0)
        {
            return;
        }

        AddToGraph(result.Elements, result.Relationships, focusId: element.Id);
    }

    // "All direct" acts on the clicked node only, with the same relationship types the menu counts.
    private void FindAllOutgoingRelationships(CodeElement element)
    {
        var result = _explorer.FindOutgoingRelationships(element.Id, RelationshipTypeExtensions.ExplorableTypes);
        AddToGraph(result.Elements, result.Relationships, focusId: element.Id);
    }

    /// <summary>
    ///     Adds the direct neighbors (both incoming and outgoing relationships) of the element in a
    ///     single step and collapsed. Only newly added elements are collapsed - neighbors already on
    ///     the canvas keep their state (see <see cref="GraphViewState.AddToGraph" />). When invoked on
    ///     a property, only the property itself is explored (same scope as "All direct" in the menu).
    /// </summary>
    private void ExploreNeighbors(CodeElement element)
    {
        var incoming = _explorer.FindIncomingRelationships(element.Id, RelationshipTypeExtensions.ExplorableTypes);
        var outgoing = _explorer.FindOutgoingRelationships(element.Id, RelationshipTypeExtensions.ExplorableTypes);

        var elements = incoming.Elements.Union(outgoing.Elements);
        var relationships = incoming.Relationships.Union(outgoing.Relationships);

        AddToGraph(elements, relationships, true, element.Id);
    }

    private void FindAllIncomingRelationships(CodeElement element)
    {
        var result = _explorer.FindIncomingRelationships(element.Id, RelationshipTypeExtensions.ExplorableTypes);
        AddToGraph(result.Elements, result.Relationships, focusId: element.Id);
    }

    private void FindAllOutgoingRelationshipsDeep(CodeElement element)
    {
        var result = _explorer.ExploreWithAccessors(element.Id, _explorer.FindOutgoingRelationshipsDeep);
        AddToGraph(result.Elements, result.Relationships, true, element.Id);
    }

    private void FindAllIncomingRelationshipsDeep(CodeElement element)
    {
        var result = _explorer.ExploreWithAccessors(element.Id, _explorer.FindIncomingRelationshipsDeep);
        AddToGraph(result.Elements, result.Relationships, true, element.Id);
    }

    private void FocusOnOutgoingDeep(CodeElement element)
    {
        FocusAcrossBoundary(element, true);
    }

    private void FocusOnIncomingDeep(CodeElement element)
    {
        FocusAcrossBoundary(element, false);
    }


    private void FocusAcrossBoundary(CodeElement element, bool outgoing)
    {
        var graph = _state.CodeGraph;

        // The context menu hands over the canvas clone, whose hierarchy is intentionally
        // incomplete (parents are only linked while they are on the canvas). Containment is
        // decided on the element from the full code graph instead.
        var originalElement = _explorer.GetElements([element.Id]).FirstOrDefault();
        if (originalElement is null)
        {
            return;
        }

        var result = CodeGraphServices.FocusOnCrossingEdges(graph, originalElement, outgoing);
        if (!result.Success || result.NewGraph is null)
        {
            return;
        }

        PushUndo();

        var session = _state.GetSession();
        var presentationState = session.PresentationState.Clone();
        presentationState.RemoveStates(result.RemovedIds);

        _state.LoadSession(result.NewGraph, presentationState);
    }

    private void FindSpecializations(CodeElement method)
    {
        var result = _explorer.ExploreWithAccessors(method.Id, _explorer.FindSpecializations);
        AddToGraph(result.Elements, result.Relationships, focusId: method.Id);
    }

    private void FindAbstractions(CodeElement method)
    {
        var result = _explorer.ExploreWithAccessors(method.Id, _explorer.FindAbstractions);
        AddToGraph(result.Elements, result.Relationships, focusId: method.Id);
    }

    private void AddToGraph(IEnumerable<CodeElement> originalCodeElements, IEnumerable<Relationship> relationships,
        bool addCollapsed = false, string? focusId = null)
    {
        var elementsToAdd = originalCodeElements.ToList();
        var relationshipsToAdd = relationships.ToList();

        if (elementsToAdd.Count == 0 && relationshipsToAdd.Count == 0)
        {
            // Don't trigger undo
            return;
        }

        PushUndo();

        // Let the render re-center on the anchor (e.g. the node an explore was invoked on),
        // so a full re-layout does not leave the user lost. Consumed by the next render.
        _state.SetFocusHint(focusId);

        // Complete the hierarchy so newly added elements don't show up disconnected from what is
        // already on the canvas (e.g. adding a method below a namespace that is already shown fills in
        // the missing class in between). This is deliberately narrower than "complete to containing
        // types" (the toolbar command): it only fills gaps between elements that are already known,
        // never reaches out to add a containing type nobody asked for. Only the new ids are walked, not
        // the whole canvas, so the cost stays proportional to what is being added, not to canvas size.
        if (_settings.AutomaticallyFillGapsInHierarchy)
        {
            var newIds = elementsToAdd.Select(e => e.Id).ToHashSet();
            var knownIds = newIds.Union(_state.CodeGraph.Nodes.Keys).ToHashSet();

            var result = _explorer.FindGapsInHierarchy(newIds, knownIds);
            elementsToAdd.AddRange(result.Elements);
            relationshipsToAdd.AddRange(result.Relationships);
        }

        _state.AddToGraph(elementsToAdd, relationshipsToAdd, addCollapsed);
    }

    public void LoadCodeGraph(CodeGraph.Graph.CodeGraph codeGraph)
    {
        _explorer.LoadCodeGraph(codeGraph);
        Clear();
        _undoStack.Clear();
    }

    /// <summary>
    ///     Fills the canvas with the entire code graph, every container collapsed, to give an
    ///     overview right after importing a solution. Only the top-level roots stay visible and
    ///     edges roll up to them, so this is a "map" of the codebase rather than a wall of nodes.
    /// </summary>
    public void ShowCompleteGraphCollapsed(CodeGraph.Graph.CodeGraph codeGraph)
    {
        AddToGraph(codeGraph.Nodes.Values, codeGraph.GetAllRelationships(), true);
    }


    internal void HandleAddNodeToGraphRequest(AddNodeToGraphRequest request)
    {
        var nodes = request.Nodes.ToList();

        // Re-center on the added node when it is a single one (e.g. dragged from the tree);
        // for a batch there is no single anchor.
        var focusId = nodes.Count == 1 ? nodes[0].Id : null;
        AddToGraph(nodes, [], request.AddCollapsed, focusId);
    }

    internal void HandleAddSubgraphToGraphRequest(AddSubgraphToGraphRequest request)
    {
        var nodes = request.Nodes.ToList();
        if (nodes.Count == 0)
        {
            return;
        }

        var rootIds = nodes.Select(n => n.Id).ToHashSet();
        var deep = _explorer.FindAllRelationshipsDeep(rootIds);
        var allElements = nodes.Concat(deep.Elements).Distinct().ToList();
        var focusId = nodes.Count == 1 ? nodes[0].Id : null;
        AddToGraph(allElements, deep.Relationships, request.AddCollapsed, focusId);
    }

    /// <summary>
    ///     Expands every selected element by following relationships in the requested
    ///     direction (the keyboard shortcuts in the web graph). All selected elements are
    ///     processed together so the whole expansion is a single undo step; deep directions
    ///     also include property accessors via <see cref="ICodeGraphExplorer.ExploreWithAccessors" />,
    ///     while direct directions act on each selected node itself.
    /// </summary>
    internal void HandleExploreSelectedRequest(ExploreSelectedRequest request)
    {
        var selectedIds = _state.SelectedIds.ToList();
        if (selectedIds.Count == 0)
        {
            return;
        }

        // The direct directions (arrow keys) behave exactly like "All direct" in the context menu:
        // the node itself only, same relationship types as the menu counts.
        Func<string, SearchResult> explore = request.Direction switch
        {
            ExploreDirection.OutgoingRelationships => id => _explorer.FindOutgoingRelationships(id, RelationshipTypeExtensions.ExplorableTypes),
            ExploreDirection.IncomingRelationships => id => _explorer.FindIncomingRelationships(id, RelationshipTypeExtensions.ExplorableTypes),
            ExploreDirection.OutgoingRelationshipsDeep => _explorer.FindOutgoingRelationshipsDeep,
            ExploreDirection.IncomingRelationshipsDeep => _explorer.FindIncomingRelationshipsDeep,
            _ => _ => new SearchResult([], [])
        };

        var elements = new HashSet<CodeElement>();
        var relationships = new HashSet<Relationship>();
        foreach (var id in selectedIds)
        {
            var isDirect = request.Direction is ExploreDirection.OutgoingRelationships or ExploreDirection.IncomingRelationships;
            var result = isDirect ? explore(id) : _explorer.ExploreWithAccessors(id, explore);
            elements.UnionWith(result.Elements);
            relationships.UnionWith(result.Relationships);
        }

        // The deep variants can pull in large subtrees; add them collapsed like the
        // per-element context-menu commands do.
        var addCollapsed = request.Direction is ExploreDirection.OutgoingRelationshipsDeep or ExploreDirection.IncomingRelationshipsDeep;

        // With a single selected node we can re-center on it; for a multi-selection there
        // is no single anchor, so we keep the default fit-to-graph.
        var focusId = selectedIds.Count == 1 ? selectedIds[0] : null;
        AddToGraph(elements, relationships, addCollapsed, focusId);
    }

    internal void Clear()
    {
        PushUndo();
        //_undoStack.Clear();
        _state.Clear();
    }

    /// <summary>
    ///     Direct callers in one step. Unlike the strict "Calls" type filter it also includes callers
    ///     that reach the member through a lambda, delegate or method group, and leaves out event
    ///     subscriptions (see <see cref="ICodeGraphExplorer.FindIncomingCalls" />).
    /// </summary>
    private void FindIncomingCalls(CodeElement method)
    {
        if (!SupportsFindIncomingCalls(method))
        {
            return;
        }

        var callers = _explorer.ExploreWithAccessors(method.Id, _explorer.FindIncomingCalls);
        if (callers.Relationships.Count == 0)
        {
            return;
        }

        AddToGraph(callers.Elements, callers.Relationships, focusId: method.Id);
    }

    internal void FindIncomingCallsRecursive(CodeElement method)
    {
        if (!IsCallable(method))
        {
            return;
        }

        var callers = _explorer.ExploreWithAccessors(method.Id, _explorer.FindIncomingCallsRecursive);
        AddToGraph(callers.Elements, callers.Relationships, focusId: method.Id);
    }


    private void FollowIncomingCallsRecursive(CodeElement element)
    {
        if (!IsCallable(element))
        {
            return;
        }

        var result = _explorer.ExploreWithAccessors(element.Id, _explorer.FollowIncomingCallsHeuristically);
        AddToGraph(result.Elements, result.Relationships, focusId: element.Id);
    }

    private void FindInheritanceTree(CodeElement? type)
    {
        if (type is null)
        {
            return;
        }

        var relationships =
            _explorer.FindFullInheritanceTree(type.Id);
        AddToGraph(relationships.Elements, relationships.Relationships, focusId: type.Id);
    }

    private static bool IsCallable(CodeElement? method)
    {
        return method is { ElementType: CodeElementType.Method or CodeElementType.Property or CodeElementType.PropertyAccessor or CodeElementType.Event };
    }

    /// <summary>
    ///     Events are left out: they are not called but invoked, and the deferred-use rules of
    ///     <see cref="ICodeGraphExplorer.FindIncomingCalls" /> apply to methods and properties only.
    /// </summary>
    private static bool SupportsFindIncomingCalls(CodeElement element)
    {
        return element.ElementType is CodeElementType.Method or CodeElementType.Property or CodeElementType.PropertyAccessor;
    }

    private static bool SupportsSpecializationsAndAbstractions(CodeElement element)
    {
        return element.ElementType is
            CodeElementType.Class or
            CodeElementType.Interface or
            CodeElementType.Struct or
            CodeElementType.Record or
            CodeElementType.Method or
            CodeElementType.Property or
            CodeElementType.PropertyAccessor or
            CodeElementType.Event;
    }


    private void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    /// <summary>
    ///     Note that relationship type "Contains" is treated special
    /// </summary>
    public CodeGraph.Graph.CodeGraph ExportGraph()
    {
        return _state.CodeGraph;
    }

    public void ImportCycleGroup(CodeGraph.Graph.CodeGraph graph)
    {
        PushUndo();
        _state.Clear();

        // Everything is collapsed by default. This allows to import large graphs.
        var defaultState = graph.Nodes.Values.Where(c => c.Children.Any()).ToDictionary(c => c.Id, _ => true);
        var presentationState = new PresentationState(defaultState);

        var roots = graph.GetRoots();
        if (roots.Count == 1)
        {
            // Usability. If we have a single root, we expand it.
            presentationState.SetCollapsedState(roots[0].Id, false);
        }

        _state.LoadSession(graph, presentationState);
    }


    public GraphSession GetSession()
    {
        return _state.GetSession();
    }

    public CodeGraph.Graph.CodeGraph GetGraph()
    {
        return _state.CodeGraph;
    }

    public void LoadSession(GraphSession session, bool withUndo)
    {
        if (withUndo)
        {
            PushUndo();
        }

        var elements = _explorer.GetElements(session.CodeElementIds);
        _state.LoadSession(elements, session.Relationships, session.PresentationState);
    }

    internal void HandleRemoveSelectedRequest(RemoveSelectedElementsRequest request)
    {
        OnRemoveSelectedWithChildren();
    }

    private void OpenGraphHideDialog()
    {
        var currentFilter = _state.HideFilter;
        var viewModel = new GraphHideDialogViewModel(currentFilter);
        var dialog = new GraphHideDialog(viewModel)
        {
            Owner = Application.Current.MainWindow
        };

        var result = dialog.ShowDialog();
        if (result == true)
        {
            // Apply the filter from the dialog
            _state.SetHideFilter(viewModel.Filter);
        }
    }

    public void HandleCodeGraphRefactored(CodeGraphRefactored message)
    {
        // Drop cached reverse-adjacency data before the canvas re-renders below so
        // missing-neighbor badges and subsequent exploration queries see the updated model.
        _explorer.InvalidateIndex();

        // No undo because the old model does not exist anymore.

        var session = _state.GetSession();
        var canvasGraph = _state.CodeGraph;

        if (message is CodeElementsDeleted deleted)
        {
            // Any leftovers in the canvas get cleaned up.

            var newGraph = canvasGraph.Clone();
            newGraph.RemoveCodeElements(deleted.DeletedIds);

            // Cleanup unused states
            var presentationState = session.PresentationState.Clone();
            presentationState.RemoveStates(deleted.DeletedIds);

            _state.LoadSession(newGraph, presentationState, resetLayout: false);
        }
        else if (message is CodeElementsMoved moved)
        {
            // TODO May be sufficient to just check the source ids and not their children.
            // Add the same node ids with the same relationships. This fixes parent/child hierarchy.
            // We may have moved more nodes than in the graph. Or the graph is not affected at all by this movement.

            var relationships = canvasGraph.GetAllRelationships().ToList();
            var ids = canvasGraph.Nodes.Values.Select(n => n.Id).ToHashSet();

            // Is the canvas graph affected at all?
            var originalGraph = moved.Graph;
            var movedIds = new HashSet<string>();
            foreach (var element in moved.SourceIds.Select(movedId => originalGraph.Nodes[movedId]))
            {
                movedIds.UnionWith(element.GetChildrenIncludingSelf());
            }

            if (!movedIds.Intersect(ids).Any())
            {
                // None of the moved ids is in the graph
                return;
            }

            // Add the new parent to ensure the moved elements are visible with correct hierarchy
            // Since I cant move an assembly parent is never null    
            ids.Add(moved.NewParentId);

            // I use the old presentation state. Except the new parent node I should not see any different nodes.
            // However, the parent / child relationships have changed.
            var nodes = ids.Select(id => originalGraph.Nodes[id]).ToList();
            _state.LoadSession(nodes, relationships, session.PresentationState, resetLayout: false);
        }
        else if (message is RelationshipsDeleted relationshipsDeleted)
        {
            // Get rid of relationships in the canvas graph.
            _state.RemoveRelationships(relationshipsDeleted.Deleted);
        }

        // Added elements are for sure not in this graph yet.
    }
}