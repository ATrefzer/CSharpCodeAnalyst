using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Features.Graph.Filtering;
using CSharpCodeAnalyst.Features.Graph.RenderOptions;

namespace CSharpCodeAnalyst.Features.Graph;

/// <summary>
///     Render-agnostic model of the graph view: the working graph, presentation state
///     (collapsed / flags / search highlights), hide filter, display toggles, highlight
///     mode, the context-command registry and session handling.
///     This is the single source of truth. The renderers observe structural changes via <see cref="Changed" />
///     and drive via the operations below. It contains no UI so it is unit-testable.
/// </summary>
public class GraphViewState
{
    private readonly List<IRelationshipContextCommand> _edgeCommands = [];
    private readonly List<IGlobalCommand> _globalCommands = [];
    private readonly List<ICodeElementContextCommand> _nodeCommands = [];

    private readonly HashSet<string> _selectedIds = [];

    // Transient render directive: the node a render should center / zoom onto once the
    // layout settles (e.g. the element an explore command was invoked on). Set by the
    // command, consumed by the next render. Null = keep the default fit-to-graph behavior.
    private string? _focusHint;

    // Transient render directive: when true, the next render must discard any cached node
    // positions in the view and run a fresh full layout (set on Clear / full LoadSession).
    private bool _resetLayout;

    public CodeGraph.Graph.CodeGraph CodeGraph { get; private set; } = new();
    public PresentationState PresentationState { get; private set; } = new();
    public GraphHideFilter HideFilter { get; private set; } = new();

    public bool ShowFlat { get; private set; }
    public bool ShowInformationFlow { get; private set; }
    public bool ShowMissingNeighbors { get; private set; }
    public HighlightMode HighlightMode { get; private set; } = HighlightMode.EdgeHovered;

    /// <summary>
    ///     The active graph layout key (e.g. "fcose", "dagre-tb"). Cytoscape stays the
    ///     renderer; only the layout extension that computes positions changes.
    /// </summary>
    public string LayoutName { get; private set; } = "fcose";

    /// <summary>
    ///     The currently selected ids.
    ///     The web view pushes it on selection change. Commands that act on "the selected elements" read this.
    /// </summary>
    public IReadOnlyCollection<string> SelectedIds => _selectedIds;

    public IReadOnlyList<ICodeElementContextCommand> NodeCommands => _nodeCommands;
    public IReadOnlyList<IRelationshipContextCommand> EdgeCommands => _edgeCommands;
    public IReadOnlyList<IGlobalCommand> GlobalCommands => _globalCommands;

    /// <summary>Structural change: observers should re-render (and possibly re-layout).</summary>
    public event Action? Changed;

    /// <summary>The hover-highlight mode changed (a view concern, not a structural change).</summary>
    public event Action<HighlightMode>? HighlightModeChanged;

    /// <summary>The layout algorithm changed (render-only: re-layout, no rebuild).</summary>
    public event Action<string>? LayoutChanged;

    /// <summary>The selection changed (not a structural change; no re-layout needed).</summary>
    public event Action? SelectionChanged;

    /// <summary>
    ///     A decoration changed (flags / search highlights). These are PresentationState
    ///     overlays that only restyle existing elements — observers must NOT re-layout.
    /// </summary>
    public event Action? DecorationsChanged;

    /// <summary>
    ///     Missing-neighbor badge visibility toggled (overlay-only: updates badges without a re-layout).
    /// </summary>
    public event Action<bool>? MissingNeighborsVisibilityChanged;

    // ---- Command registry ---------------------------------------------------
    public void AddCommand(ICodeElementContextCommand command)
    {
        _nodeCommands.Add(command);
    }

    public void AddCommand(IRelationshipContextCommand command)
    {
        _edgeCommands.Add(command);
    }

    public void AddGlobalCommand(IGlobalCommand command)
    {
        _globalCommands.Add(command);
    }

    // ---- Display toggles ----------------------------------------------------
    public void SetShowFlat(bool value)
    {
        ShowFlat = value;
        RaiseChanged();
    }

    public void SetShowInformationFlow(bool value)
    {
        ShowInformationFlow = value;
        RaiseChanged();
    }

    public void SetShowMissingNeighbors(bool value)
    {
        ShowMissingNeighbors = value;
        MissingNeighborsVisibilityChanged?.Invoke(value);
    }

    public void SetHighlightMode(HighlightMode mode)
    {
        HighlightMode = mode;
        HighlightModeChanged?.Invoke(mode);
    }

    public void SetLayout(string name)
    {
        LayoutName = name;
        LayoutChanged?.Invoke(name);
    }

    public void SetHideFilter(GraphHideFilter filter)
    {
        HideFilter = filter;
        RaiseChanged();
    }

    /// <summary>
    ///     Marks the node a following render should center / zoom onto (the anchor of an
    ///     explore action). Overwrites any previous, unconsumed hint.
    /// </summary>
    public void SetFocusHint(string? id)
    {
        _focusHint = id;
    }

    /// <summary>
    ///     Returns the pending focus hint and clears it, so it affects exactly the next render
    ///     and not later, unrelated ones (collapse, decorations, …).
    /// </summary>
    public string? ConsumeFocusHint()
    {
        var hint = _focusHint;
        _focusHint = null;
        return hint;
    }

    /// <summary>
    ///     Returns whether the next render should discard previous view positions and run a
    ///     full layout (e.g. after Clear or loading a new cycle group / session), and clears it.
    /// </summary>
    public bool ConsumeResetLayout()
    {
        var reset = _resetLayout;
        _resetLayout = false;
        return reset;
    }

    public void SetSelection(IEnumerable<string> ids)
    {
        var incoming = ids.ToList();
        if (_selectedIds.SetEquals(incoming))
        {
            // No actual change
            return;
        }

        _selectedIds.Clear();
        _selectedIds.UnionWith(incoming);
        SelectionChanged?.Invoke();
    }

    // ---- Decorations (flags / search highlights) ----------------------------
    // The data lives in PresentationState; these ops mutate it and raise DecorationsChanged
    // so every adapter restyles WITHOUT a re-layout.
    public bool IsFlagged(string id)
    {
        return PresentationState.IsFlagged(id);
    }

    public void ToggleFlag(string id)
    {
        PresentationState.SetFlaggedState(id, !PresentationState.IsFlagged(id));
        DecorationsChanged?.Invoke();
    }

    public void ToggleFlag(string sourceId, string targetId)
    {
        var key = (sourceId, targetId);
        PresentationState.SetFlaggedState(key, !PresentationState.IsFlagged(key));
        DecorationsChanged?.Invoke();
    }

    public void ClearAllFlags()
    {
        PresentationState.ClearAllFlags();
        DecorationsChanged?.Invoke();
    }

    public void SetSearchHighlights(IEnumerable<string> nodeIds)
    {
        PresentationState.ClearAllSearchHighlights();
        foreach (var id in nodeIds)
        {
            PresentationState.SetSearchHighlightedState(id, true);
        }

        DecorationsChanged?.Invoke();
    }

    public void ClearSearchHighlights()
    {
        PresentationState.ClearAllSearchHighlights();
        DecorationsChanged?.Invoke();
    }

    // ---- Collapse / expand --------------------------------------------------
    public void Collapse(string id)
    {
        _focusHint ??= id;
        PresentationState.SetCollapsedState(id, true);
        RaiseChanged();
    }

    public void Expand(string id)
    {
        _focusHint ??= id;
        PresentationState.SetCollapsedState(id, false);
        RaiseChanged();
    }

    public bool IsCollapsed(string id)
    {
        return PresentationState.IsCollapsed(id);
    }

    // ---- Add / remove -------------------------------------------------------
    public List<CodeElement> AddToGraph(IEnumerable<CodeElement> originalCodeElements,
        IEnumerable<Relationship> newRelationships, bool addCollapsed)
    {
        var integrated = AddToGraphInternal(originalCodeElements, newRelationships);

        if (addCollapsed)
        {
            foreach (var codeElement in integrated.Where(c => c.Children.Any()))
            {
                PresentationState.SetCollapsedState(codeElement.Id, true);
            }
        }

        RaiseChanged();
        return integrated;
    }

    public void RemoveRelationships(List<Relationship> relationships)
    {
        foreach (var relationship in relationships)
        {
            CodeGraph.Nodes[relationship.SourceId].Relationships.Remove(relationship);
        }

        RaiseChanged();
    }

    public void RemoveElements(HashSet<string> idsToRemove)
    {
        if (idsToRemove.Count == 0)
        {
            return;
        }

        CodeGraph.RemoveCodeElements(idsToRemove);
        PresentationState.RemoveStates(idsToRemove);
        RaiseChanged();
    }

    // ---- Sessions -----------------------------------------------------------
    public GraphSession GetSession()
    {
        return GraphSession.Create("", CodeGraph, PresentationState);
    }

    public void LoadSession(List<CodeElement> codeElements, List<Relationship> relationships, PresentationState state,
        bool resetLayout = true)
    {
        ClearData();
        AddToGraphInternal(codeElements, relationships);
        PresentationState = state;
        if (resetLayout)
        {
            _resetLayout = true;
            _focusHint = null;
        }
        RaiseChanged();
    }

    public void LoadSession(CodeGraph.Graph.CodeGraph newGraph, PresentationState? presentationState,
        bool resetLayout = true)
    {
        PresentationState = presentationState ?? new PresentationState();
        CodeGraph = newGraph;
        if (resetLayout)
        {
            _resetLayout = true;
            _focusHint = null;
        }
        RaiseChanged();
    }

    public void Clear()
    {
        ClearData();
        _resetLayout = true;
        _focusHint = null;
        RaiseChanged();
    }

    private void ClearData()
    {
        CodeGraph = new CodeGraph.Graph.CodeGraph();
        PresentationState = new PresentationState();
    }

    private List<CodeElement> AddToGraphInternal(IEnumerable<CodeElement> originalCodeElements,
        IEnumerable<Relationship> newRelationships)
    {
        var integrated = IntegrateNewFromOriginal(originalCodeElements);

        // Add relationships we explicitly requested.
        foreach (var newRelationship in newRelationships)
        {
            var sourceElement = CodeGraph.Nodes[newRelationship.SourceId];
            sourceElement.Relationships.Add(newRelationship);
        }

        return integrated;
    }

    /// <summary>
    ///     Adds the new nodes, integrating hierarchical relationships from original master
    ///     nodes. Parent / child connections not present in this graph are discarded.
    /// </summary>
    private List<CodeElement> IntegrateNewFromOriginal(IEnumerable<CodeElement> originalCodeElements)
    {
        var integrated = new List<CodeElement>();
        foreach (var originalElement in originalCodeElements)
        {
            var result = CodeGraph.IntegrateCodeElementFromOriginal(originalElement);
            if (result.IsAdded)
            {
                integrated.Add(result.CodeElement);
            }
        }

        return integrated;
    }

    private void RaiseChanged()
    {
        Changed?.Invoke();
    }
}