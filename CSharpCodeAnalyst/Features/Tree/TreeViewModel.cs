using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using CSharpCodeAnalyst.AnalyzerSdk.Messages;
using CSharpCodeAnalyst.AnalyzerSdk.Wpf;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.CodeGraph.Search;
using CSharpCodeAnalyst.Features.Refactoring;
using CSharpCodeAnalyst.Resources;
using CSharpCodeAnalyst.Shared.Messages;
using CSharpCodeAnalyst.Shared.Services;

namespace CSharpCodeAnalyst.Features.Tree;

public class TreeViewModel : INotifyPropertyChanged
{
    private const int BulkSpliceThreshold = 64;
    private static readonly TimeSpan DefaultOverlayDelay = TimeSpan.FromMilliseconds(150);

    private readonly Dictionary<string, TreeItemViewModel> _codeElementIdToViewModel = new();
    private readonly MessageBus _messaging;
    private readonly TimeSpan _overlayDelay;
    private readonly RefactoringService _refactoringService;
    private CodeGraph.Graph.CodeGraph? _codeGraph;
    private bool _isSearching;
    private string? _lastSelectedCodeElement;
    private IReadOnlyList<TreeItemViewModel> _rootItems = [];
    private CancellationTokenSource? _searchCts;
    private long _searchGeneration;
    private string _searchStatusText = string.Empty;
    private string _searchText;
    private TreeItemViewModel? _selectedItem;
    private IReadOnlyList<TreeItemViewModel> _selectedItems = [];

    public TreeViewModel(MessageBus messaging, RefactoringService refactoringService)
        : this(messaging, refactoringService, DefaultOverlayDelay)
    {
    }

    internal TreeViewModel(MessageBus messaging, RefactoringService refactoringService, TimeSpan overlayDelay)
    {
        _messaging = messaging;
        _refactoringService = refactoringService;
        _overlayDelay = overlayDelay;
        _searchText = string.Empty;

        SearchCommand = new WpfCommand(() => _ = ExecuteSearchAsync());
        CancelSearchCommand = new WpfCommand(CancelSearch);
        CollapseTreeCommand = new WpfCommand(CollapseTree);
        ClearSearchCommand = new WpfCommand(() => _ = ClearSearchAsync());
        AddNodeToGraphCommand = new WpfCommand(AddNodesToGraph, CanAddNodesToGraph);
        ExploreInFeatureMapCommand = new WpfCommand(ExploreInFeatureMap, CanExploreInFeatureMap);
        CopyToClipboardCommand = new WpfCommand(OnCopyToClipboard, CanCopyToClipboard);
        PreviewCodeCommand = new WpfCommand(PreviewCode, CanPreviewCode);
        JumpToCodeCommand = new WpfCommand(JumpToCode, CanJumpToCode);

        // Refactoring
        DeleteFromModelCommand = new WpfCommand(RefactoringDeleteCodeElement, RefactoringCanDeleteCodeElement);
        CreateCodeElementCommand = new WpfCommand(RefactoringCreateCodeElement, RefactoringCanCreateCodeElement);

        SetMovementTargetCommand = new WpfCommand(RefactoringSetMovementTarget, RefactoringCanSetMovementTarget);
        MoveCommand = new WpfCommand(RefactoringMoveCodeElement, RefactoringCanMoveCodeElement);
        ClearMovementTargetCommand = new WpfCommand(ClearMovementTarget);
    }

    /// <summary>
    ///     Optional test seam to override how search text is compiled into an <see cref="IExpression" />.
    /// </summary>
    internal Func<string, IExpression>? ExpressionFactory { get; set; }

    public ICommand CollapseTreeCommand { get; }
    public ICommand ClearSearchCommand { get; }
    public ICommand CancelSearchCommand { get; }

    public BulkObservableCollection<TreeItemViewModel> VisibleItems { get; } = [];

    public TreeItemViewModel? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (ReferenceEquals(_selectedItem, value))
            {
                return;
            }

            _selectedItem = value;
            _selectedItems = value != null ? [value] : [];
            if (value?.CodeElement != null)
            {
                _lastSelectedCodeElement = value.CodeElement.Id;
            }

            OnPropertyChanged(nameof(SelectedItem));
        }
    }

    public IReadOnlyList<TreeItemViewModel> SelectedItems => _selectedItems;

    public void UpdateSelectedItems(IReadOnlyList<TreeItemViewModel> selectedItems)
    {
        _selectedItems = selectedItems;

        if (_selectedItem?.CodeElement != null && _selectedItems.Contains(_selectedItem))
        {
            _lastSelectedCodeElement = _selectedItem.CodeElement.Id;
        }
        else
        {
            for (var i = _selectedItems.Count - 1; i >= 0; i--)
            {
                if (_selectedItems[i].CodeElement is { } element)
                {
                    _lastSelectedCodeElement = element.Id;
                    break;
                }
            }
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (_searchText == value)
            {
                return;
            }

            _searchText = value;
            OnPropertyChanged(nameof(SearchText));
        }
    }

    public bool IsSearching
    {
        get => _isSearching;
        private set
        {
            if (_isSearching == value)
            {
                return;
            }

            _isSearching = value;
            OnPropertyChanged(nameof(IsSearching));
        }
    }

    public string SearchStatusText
    {
        get => _searchStatusText;
        private set
        {
            if (_searchStatusText == value)
            {
                return;
            }

            _searchStatusText = value;
            OnPropertyChanged(nameof(SearchStatusText));
            OnPropertyChanged(nameof(HasSearchStatus));
        }
    }

    public bool HasSearchStatus => !string.IsNullOrEmpty(_searchStatusText);

    public ICommand SearchCommand { get; }
    public ICommand AddNodeToGraphCommand { get; private set; }
    public ICommand ExploreInFeatureMapCommand { get; }
    public ICommand DeleteFromModelCommand { get; }
    public ICommand CopyToClipboardCommand { get; private set; }
    public ICommand PreviewCodeCommand { get; }
    public ICommand JumpToCodeCommand { get; }
    public ICommand CreateCodeElementCommand { get; private set; }

    public ICommand SetMovementTargetCommand { get; private set; }
    public ICommand MoveCommand { get; private set; }
    public ICommand ClearMovementTargetCommand { get; private set; }

    public bool HasMovementTarget => _refactoringService.GetMovementTarget() != null;
    public string MovementTargetName => _refactoringService.GetMovementTarget()?.Name ?? string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    private IReadOnlyList<TreeItemViewModel> GetEffectiveSelectedItems()
    {
        if (_selectedItems.Count > 0)
        {
            return _selectedItems;
        }

        return _selectedItem != null ? [_selectedItem] : [];
    }

    private TreeItemViewModel? GetSingleSelectedItem()
    {
        var items = GetEffectiveSelectedItems();
        return items.Count == 1 ? items[0] : null;
    }

    private List<CodeElement> GetSelectedCodeElements()
    {
        var items = GetEffectiveSelectedItems();
        var elements = new List<CodeElement>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].CodeElement is { } element)
            {
                elements.Add(element);
            }
        }

        return elements;
    }

    private bool RefactoringCanMoveCodeElement()
    {
        var items = GetEffectiveSelectedItems();
        if (items.Count == 0)
        {
            return false;
        }

        var ids = new HashSet<string>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var id = items[i].CodeElement?.Id;
            if (id == null)
            {
                return false;
            }

            ids.Add(id);
        }

        return _refactoringService.CanMoveCodeElements(ids);
    }

    private void RefactoringMoveCodeElement()
    {
        var items = GetEffectiveSelectedItems();
        if (items.Count == 0)
        {
            return;
        }

        var ids = new HashSet<string>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var id = items[i].CodeElement?.Id;
            if (id == null)
            {
                return;
            }

            ids.Add(id);
        }

        _refactoringService.MoveCodeElements(ids);
        NotifyMovementTargetChanged();
    }

    private bool RefactoringCanSetMovementTarget()
    {
        return GetSingleSelectedItem() is { CodeElement: { } element }
               && _refactoringService.CanSetMovementTarget(element.Id);
    }

    private void RefactoringSetMovementTarget()
    {
        if (GetSingleSelectedItem() is not { CodeElement: { } element })
        {
            return;
        }

        _refactoringService.SetMovementTarget(element.Id);
        NotifyMovementTargetChanged();
    }

    private void ClearMovementTarget()
    {
        _refactoringService.ClearMovementTarget();
        NotifyMovementTargetChanged();
    }

    private void NotifyMovementTargetChanged()
    {
        OnPropertyChanged(nameof(HasMovementTarget));
        OnPropertyChanged(nameof(MovementTargetName));
    }

    private bool CanCopyToClipboard()
    {
        return !string.IsNullOrEmpty(GetClipboardTextForSelection());
    }

    internal string GetClipboardTextForSelection()
    {
        var elements = GetSelectedCodeElements();
        if (elements.Count == 0)
        {
            return string.Empty;
        }

        return string.Join(
            Environment.NewLine,
            elements.Select(e => e.FullName).Where(name => !string.IsNullOrEmpty(name)));
    }

    private void OnCopyToClipboard()
    {
        var text = GetClipboardTextForSelection();
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        Clipboard.SetText(text);
    }

    private bool CanPreviewCode()
    {
        return GetSingleSelectedItem() is { CodeElement: { } element }
               && SourceLocationNavigator.CanPreview(element);
    }

    private void PreviewCode()
    {
        if (GetSingleSelectedItem() is { CodeElement: { } element } && SourceLocationNavigator.CanPreview(element))
        {
            _messaging.Publish(new PreviewCodeRequest($"{element.ElementType}: {element.Name}", element.SourceLocations));
        }
    }

    private bool CanJumpToCode()
    {
        return GetSingleSelectedItem() is { CodeElement: { } element }
               && SourceLocationNavigator.CanJump(element);
    }

    private void JumpToCode()
    {
        if (GetSingleSelectedItem() is { CodeElement: { } element })
        {
            SourceLocationNavigator.JumpTo(element);
        }
    }

    public Task ClearSearchAsync()
    {
        SearchText = string.Empty;
        return ExecuteSearchAsync();
    }

    public void CancelSearch()
    {
        CancelActiveSearch();
    }

    private void CancelActiveSearch()
    {
        _searchGeneration++;
        _searchCts?.Cancel();
        _searchCts = null;
        IsSearching = false;
    }

    private void CollapseTree()
    {
        CancelActiveSearch();
        CollapseTree(_rootItems);
        RebuildVisibleItems(preserveSelection: false);
    }

    private bool CanAddNodesToGraph()
    {
        return GetSelectedCodeElements().Count > 0;
    }

    private void AddNodesToGraph()
    {
        var elements = GetSelectedCodeElements();
        if (elements.Count == 0)
        {
            return;
        }

        // Forward to GraphViewModel. see MainViewModel.
        if (elements.Count == 1)
        {
            _messaging.Publish(new AddNodeToGraphRequest(elements[0]));
        }
        else
        {
            _messaging.Publish(new AddNodeToGraphRequest(elements, addCollapsed: false));
        }
    }

    private bool CanExploreInFeatureMap()
    {
        if (GetSingleSelectedItem() is not { CodeElement: { IsExternal: false } element })
        {
            return false;
        }

        // Enabled for any internal type or any member contained inside an internal type.
        var current = element;
        while (current is not null)
        {
            if (current.IsType())
            {
                return !current.IsExternal;
            }

            current = current.Parent;
        }

        return false;
    }

    private void ExploreInFeatureMap()
    {
        if (GetSingleSelectedItem() is { CodeElement: { } element })
        {
            _messaging.Publish(new ExploreInFeatureMapRequest(element));
        }
    }

    public void HandleCodeGraphRefactored(CodeGraphRefactored message)
    {
        // Note: Graph is actually the same
        if (message is CodeElementCreated created)
        {
            RefactoringCodeElementAdded(created);
        }
        else if (message is CodeElementsDeleted deleted)
        {
            RefactoringCodeElementDeleted(deleted.DeletedElementId, deleted.ParentId, deleted.DeletedIds);
        }
        else if (message is CodeElementsMoved moved)
        {
            LoadCodeGraph(moved.Graph);
            if (moved.SourceIds.Count == 1)
            {
                _messaging.Publish(new LocateInTreeRequest(moved.SourceIds.Single()));
            }
            else
            {
                _messaging.Publish(new LocateInTreeRequest(moved.NewParentId));
            }
        }
        else if (message is RelationshipsDeleted relationshipsDeleted)
        {
            // We already have the latest code graph, so no action needed.
            Debug.Assert(!_codeGraph!.DeleteRelationships(relationshipsDeleted.Deleted));
        }
    }

    private void RefactoringCodeElementDeleted(string deletedElementId, string? parentId, HashSet<string> deletedIds)
    {
        CancelActiveSearch();

        if (!_codeElementIdToViewModel.TryGetValue(deletedElementId, out var deletedVm))
        {
            return;
        }

        if (parentId != null && _codeElementIdToViewModel.TryGetValue(parentId, out var parentViewModel))
        {
            parentViewModel.RemoveChild(deletedVm);
        }
        else if (deletedVm.Parent != null)
        {
            // External roots sit under the virtual "External" root node.
            deletedVm.Parent.RemoveChild(deletedVm);
        }
        else
        {
            var updatedRoots = _rootItems.Where(r => !ReferenceEquals(r, deletedVm)).ToList();
            _rootItems = updatedRoots;
        }

        foreach (var id in deletedIds)
        {
            _codeElementIdToViewModel.Remove(id);
        }

        if (_selectedItems.Count > 0)
        {
            _selectedItems = _selectedItems
                .Where(i => i.CodeElement == null || !deletedIds.Contains(i.CodeElement.Id))
                .ToList();
        }

        if (_selectedItem?.CodeElement != null && deletedIds.Contains(_selectedItem.CodeElement.Id))
        {
            SelectedItem = null;
        }

        if (_lastSelectedCodeElement != null && deletedIds.Contains(_lastSelectedCodeElement))
        {
            _lastSelectedCodeElement = null;
        }

        RebuildVisibleItems(preserveSelection: true);
    }

    private void RefactoringCodeElementAdded(CodeElementCreated created)
    {
        CancelActiveSearch();

        var newElement = created.NewElement;
        var parent = newElement.Parent;

        if (parent == null)
        {
            var newTreeItem = CreateTreeViewItem(newElement, null, 0);
            var updatedRoots = new List<TreeItemViewModel>(_rootItems.Count + 1);
            updatedRoots.AddRange(_rootItems);
            updatedRoots.Add(newTreeItem);
            _rootItems = updatedRoots;
        }
        else if (_codeElementIdToViewModel.TryGetValue(parent.Id, out var parentViewModel))
        {
            var newTreeItem = CreateTreeViewItem(newElement, parentViewModel, parentViewModel.Depth + 1);
            parentViewModel.AddChild(newTreeItem);
            parentViewModel.SetExpandedSilent(true);
            EnsureAncestorsVisibleAndExpanded(parentViewModel);
        }

        RebuildVisibleItems(preserveSelection: true);
    }

    /// <summary>
    ///     Creates a code element at the root level (e.g., Assembly).
    ///     Public method to be called from UI when right-clicking empty space.
    /// </summary>
    public void RefactoringCreateCodeElementAtRoot()
    {
        _refactoringService.CreateCodeElement(null);
    }

    private bool RefactoringCanCreateCodeElement()
    {
        // Only enabled for a single selected item (empty-space root creation uses its own context menu).
        return GetSingleSelectedItem() is { CodeElement: { } element }
               && _refactoringService.CanCreateCodeElement(element.Id);
    }

    private void RefactoringCreateCodeElement()
    {
        if (GetSingleSelectedItem() is not { CodeElement: { } element })
        {
            return;
        }

        _refactoringService.CreateCodeElement(element.Id);
    }

    private bool RefactoringCanDeleteCodeElement()
    {
        // Intentionally restricted to single selection: destructive without undo.
        return GetSingleSelectedItem() is { CodeElement: not null };
    }

    private void RefactoringDeleteCodeElement()
    {
        if (GetSingleSelectedItem() is { CodeElement: { } element })
        {
            _refactoringService.DeleteCodeElementAndAllChildren(element.Id);
        }
    }

    public void LoadCodeGraph(CodeGraph.Graph.CodeGraph codeGraph)
    {
        CancelActiveSearch();

        _codeGraph = codeGraph;
        _codeElementIdToViewModel.Clear();
        _selectedItems = [];
        SelectedItem = null;
        _lastSelectedCodeElement = null;
        SearchText = string.Empty;
        SearchStatusText = string.Empty;

        var rootNodes = codeGraph.Nodes.Values
            .Where(n => n.Parent == null)
            .ToList();

        // Separate internal and external root nodes
        var internalRoots = rootNodes.Where(n => !n.IsExternal).OrderBy(n => n.Name);
        var externalRoots = rootNodes.Where(n => n.IsExternal).OrderBy(n => n.Name).ToList();

        var roots = new List<TreeItemViewModel>();

        // Add internal roots directly
        foreach (var rootNode in internalRoots)
        {
            roots.Add(CreateTreeViewItem(rootNode, null, 0));
        }

        // If there are external elements, add them under an "External" virtual root
        if (externalRoots.Count > 0)
        {
            var externalRootItem = new TreeItemViewModel(OnItemExpandedChanged)
            {
                Name = "External",
                Type = "Virtual Root",
                CodeElement = null, // Virtual node - no actual CodeElement
                Parent = null,
                Depth = 0
            };

            var externalChildren = new List<TreeItemViewModel>(externalRoots.Count);
            foreach (var externalRoot in externalRoots)
            {
                externalChildren.Add(CreateTreeViewItem(externalRoot, externalRootItem, 1));
            }

            externalRootItem.SetChildren(externalChildren);
            roots.Add(externalRootItem);
        }

        _rootItems = roots;
        VisibleItems.ReplaceAll(roots);
    }

    private TreeItemViewModel CreateTreeViewItem(CodeElement element, TreeItemViewModel? parent, int depth)
    {
        var item = new TreeItemViewModel(OnItemExpandedChanged)
        {
            Name = element.Name,
            Type = element.ElementType.ToString(),
            CodeElement = element,
            Parent = parent,
            Depth = depth
        };
        _codeElementIdToViewModel[element.Id] = item;

        if (element.Children.Count > 0)
        {
            var orderedChildren = element.Children.OrderBy(c => c.Name).ToList();
            var childVms = new List<TreeItemViewModel>(orderedChildren.Count);
            for (var i = 0; i < orderedChildren.Count; i++)
            {
                childVms.Add(CreateTreeViewItem(orderedChildren[i], item, depth + 1));
            }

            item.SetChildren(childVms);
        }

        return item;
    }

    private void OnItemExpandedChanged(TreeItemViewModel item)
    {
        CancelActiveSearch();

        var index = VisibleItems.IndexOf(item);
        if (index < 0)
        {
            return;
        }

        if (item.IsExpanded)
        {
            var descendants = new List<TreeItemViewModel>();
            CollectVisibleDescendants(item, descendants);
            if (descendants.Count == 0)
            {
                return;
            }

            if (descendants.Count <= BulkSpliceThreshold)
            {
                for (var i = 0; i < descendants.Count; i++)
                {
                    VisibleItems.Insert(index + 1 + i, descendants[i]);
                }
            }
            else
            {
                var previousSelection = _selectedItem;
                VisibleItems.InsertRange(index + 1, descendants);
                RestoreSelection(previousSelection);
            }
        }
        else
        {
            var start = index + 1;
            var removeCount = 0;

            while (start + removeCount < VisibleItems.Count && VisibleItems[start + removeCount].Depth > item.Depth)
            {
                removeCount++;
            }

            if (removeCount == 0)
            {
                return;
            }

            var removedSet = new HashSet<TreeItemViewModel>(removeCount);
            for (var i = 0; i < removeCount; i++)
            {
                removedSet.Add(VisibleItems[start + i]);
            }

            var effectiveSelection = GetEffectiveSelectedItems();
            var anySelectedInSubtree = effectiveSelection.Any(removedSet.Contains);
            var remainingOutside = effectiveSelection.Where(s => !removedSet.Contains(s)).ToList();
            var promoteParentSelection = anySelectedInSubtree && remainingOutside.Count == 0;
            var targetSelection = promoteParentSelection
                ? item
                : (remainingOutside.Count > 0 ? remainingOutside[0] : _selectedItem);

            if (removeCount <= BulkSpliceThreshold)
            {
                if (promoteParentSelection)
                {
                    SelectedItem = item;
                }

                for (var i = start + removeCount - 1; i >= start; i--)
                {
                    VisibleItems.RemoveAt(i);
                }
            }
            else
            {
                VisibleItems.RemoveRange(start, removeCount);
                RestoreSelection(targetSelection);
            }
        }
    }

    private void RestoreSelection(TreeItemViewModel? target)
    {
        if (target != null && !ReferenceEquals(_selectedItem, target))
        {
            SelectedItem = target;
        }
    }

    public void ExecuteSearch()
    {
        _ = ExecuteSearchAsync();
    }

    public async Task ExecuteSearchAsync()
    {
        _searchCts?.Cancel();
        var generation = ++_searchGeneration;

        using var cts = new CancellationTokenSource();
        _searchCts = cts;
        var ct = cts.Token;

        var rootsSnapshot = _rootItems;
        var searchText = SearchText;
        var expressionFactory = ExpressionFactory;

        try
        {
            var searchTask = Task.Run(
                () => ComputeSearch(rootsSnapshot, searchText, expressionFactory, ct),
                ct);

            if (!searchTask.IsCompleted)
            {
                if (_overlayDelay > TimeSpan.Zero)
                {
                    using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var delayTask = Task.Delay(_overlayDelay, delayCts.Token);
                    var finished = await Task.WhenAny(searchTask, delayTask);
                    if (finished == delayTask && !ct.IsCancellationRequested && generation == _searchGeneration)
                    {
                        IsSearching = true;
                    }
                    else
                    {
                        delayCts.Cancel();
                    }
                }
                else
                {
                    IsSearching = true;
                }
            }

            var result = await searchTask;
            if (ct.IsCancellationRequested || generation != _searchGeneration)
            {
                return;
            }

            CommitSearchResult(result);
        }
        catch (OperationCanceledException)
        {
            // Cancelled by user or superseded by a newer search/tree change.
            // Previous tree state and VisibleItems remain completely untouched.
        }
        finally
        {
            if (ReferenceEquals(_searchCts, cts))
            {
                _searchCts = null;
            }

            if (generation == _searchGeneration)
            {
                IsSearching = false;
            }
        }
    }

    private static SearchResult ComputeSearch(
        IReadOnlyList<TreeItemViewModel> roots,
        string searchText,
        Func<string, IExpression>? expressionFactory,
        CancellationToken ct)
    {
        var updates = new List<NodeStateUpdate>();
        var visibleRows = new List<TreeItemViewModel>();

        if (string.IsNullOrWhiteSpace(searchText))
        {
            ComputeReset(roots, keepHighlighting: false, includeInVisibleRows: true, updates, visibleRows, ct);
            return new SearchResult(updates, visibleRows, LocateLastSelected: false, MatchCount: null);
        }

        if (searchText.Trim() == "!")
        {
            ComputeReset(roots, keepHighlighting: true, includeInVisibleRows: true, updates, visibleRows, ct);
            return new SearchResult(updates, visibleRows, LocateLastSelected: true, MatchCount: null);
        }

        // No negation here: matching expands and highlights every ancestor of a match, so
        // an excluding search would match nearly everything and unfold the whole tree at once.
        var expr = expressionFactory != null
            ? expressionFactory(searchText)
            : SearchExpressionFactory.CreateSearchExpression(searchText, SearchExpressionFactory.TextSearchField.Name, false);

        var matchCount = 0;
        ComputeFilter(roots, expr, updates, visibleRows, ref matchCount, ct);
        return new SearchResult(updates, visibleRows, LocateLastSelected: false, MatchCount: matchCount);
    }

    private static void ComputeReset(
        IReadOnlyList<TreeItemViewModel> items,
        bool keepHighlighting,
        bool includeInVisibleRows,
        List<NodeStateUpdate> updates,
        List<TreeItemViewModel> visibleRows,
        CancellationToken ct)
    {
        for (var i = 0; i < items.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            var item = items[i];
            var children = item.Children;
            var hasVisibleChildren = children.Count > 0;
            var isHighlighted = keepHighlighting && item.IsHighlighted;
            var isExpanded = item.IsExpanded;

            if (!item.IsVisible || item.IsHighlighted != isHighlighted || item.HasVisibleChildren != hasVisibleChildren)
            {
                updates.Add(new NodeStateUpdate(item, IsVisible: true, isHighlighted, isExpanded, hasVisibleChildren));
            }

            if (includeInVisibleRows)
            {
                visibleRows.Add(item);
            }

            if (children.Count > 0)
            {
                ComputeReset(children, keepHighlighting, includeInVisibleRows && isExpanded, updates, visibleRows, ct);
            }
        }
    }

    private static bool ComputeFilter(
        IReadOnlyList<TreeItemViewModel> items,
        IExpression expr,
        List<NodeStateUpdate> updates,
        List<TreeItemViewModel> visibleRows,
        ref int matchCount,
        CancellationToken ct)
    {
        var anyMatch = false;

        for (var i = 0; i < items.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            var item = items[i];
            var insertIndex = visibleRows.Count;
            visibleRows.Add(item);

            var matchesSearch = expr.Evaluate(item.CodeElement);
            if (matchesSearch)
            {
                matchCount++;
            }

            var children = item.Children;
            var childrenMatch = children.Count > 0 && ComputeFilter(children, expr, updates, visibleRows, ref matchCount, ct);

            var isVisible = matchesSearch || childrenMatch;
            var isExpanded = childrenMatch || item.IsExpanded;
            var hasVisibleChildren = childrenMatch;

            if (!isVisible)
            {
                visibleRows.RemoveAt(insertIndex);
            }

            if (item.IsVisible != isVisible ||
                item.IsHighlighted != matchesSearch ||
                item.IsExpanded != isExpanded ||
                item.HasVisibleChildren != hasVisibleChildren)
            {
                updates.Add(new NodeStateUpdate(item, isVisible, matchesSearch, isExpanded, hasVisibleChildren));
            }

            if (isVisible)
            {
                anyMatch = true;
            }
        }

        return anyMatch;
    }

    private void CommitSearchResult(SearchResult result)
    {
        for (var i = 0; i < result.Updates.Count; i++)
        {
            var update = result.Updates[i];
            update.Item.ApplyState(update.IsVisible, update.IsHighlighted, update.IsExpanded, update.HasVisibleChildren);
        }

        _selectedItems = [];
        VisibleItems.ReplaceAll(result.VisibleRows);
        SearchStatusText = FormatSearchStatus(result.MatchCount);

        if (result.LocateLastSelected && !string.IsNullOrEmpty(_lastSelectedCodeElement))
        {
            // Since the user kept the highlighting with '!', keep the location as well.
            if (_codeGraph != null && _codeGraph.Nodes.ContainsKey(_lastSelectedCodeElement))
            {
                _messaging.Publish(new LocateInTreeRequest(_lastSelectedCodeElement));
            }
        }
    }

    private static string FormatSearchStatus(int? matchCount)
    {
        return matchCount switch
        {
            null => string.Empty,
            0 => Strings.TreeSearch_NoMatches,
            1 => Strings.TreeSearch_OneMatch,
            var count => string.Format(Strings.TreeSearch_MatchesCount, count)
        };
    }

    public TreeItemViewModel? ExpandParents(string codeElementId)
    {
        CancelActiveSearch();

        if (!_codeElementIdToViewModel.TryGetValue(codeElementId, out var target))
        {
            return null;
        }

        target.SetVisibleSilent(true);
        target.RefreshHasVisibleChildren();
        EnsureAncestorsVisibleAndExpanded(target);

        RebuildVisibleItems(preserveSelection: false);
        SelectedItem = target;
        return target;
    }

    private static void EnsureAncestorsVisibleAndExpanded(TreeItemViewModel item)
    {
        var current = item.Parent;
        while (current != null)
        {
            current.SetVisibleSilent(true);
            current.SetExpandedSilent(true);
            current.SetHasVisibleChildrenSilent(true);
            current = current.Parent;
        }
    }

    private static void CollapseTree(IReadOnlyList<TreeItemViewModel> items)
    {
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.Children.Count > 0)
            {
                CollapseTree(item.Children);
            }

            item.SetExpandedSilent(false);
        }
    }

    private void RebuildVisibleItems(bool preserveSelection)
    {
        var previousSelection = preserveSelection ? _selectedItem : null;
        var rows = new List<TreeItemViewModel>();
        CollectVisibleRows(_rootItems, rows);
        if (!preserveSelection)
        {
            _selectedItems = [];
        }

        VisibleItems.ReplaceAll(rows);

        if (previousSelection != null && rows.Contains(previousSelection))
        {
            RestoreSelection(previousSelection);
        }
    }

    private static void CollectVisibleRows(IReadOnlyList<TreeItemViewModel> items, List<TreeItemViewModel> rows)
    {
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (!item.IsVisible)
            {
                continue;
            }

            rows.Add(item);
            if (item.IsExpanded && item.Children.Count > 0)
            {
                CollectVisibleRows(item.Children, rows);
            }
        }
    }

    private static void CollectVisibleDescendants(TreeItemViewModel parent, List<TreeItemViewModel> rows)
    {
        var children = parent.Children;
        for (var i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (!child.IsVisible)
            {
                continue;
            }

            rows.Add(child);
            if (child.IsExpanded && child.Children.Count > 0)
            {
                CollectVisibleDescendants(child, rows);
            }
        }
    }

    public string GetRefactoringNewMoveParent()
    {
        var target = _refactoringService.GetMovementTarget();
        return target?.Name != null ? target.Name : string.Empty;
    }

    private void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

internal readonly record struct NodeStateUpdate(
    TreeItemViewModel Item,
    bool IsVisible,
    bool IsHighlighted,
    bool IsExpanded,
    bool HasVisibleChildren);

internal sealed record SearchResult(
    List<NodeStateUpdate> Updates,
    List<TreeItemViewModel> VisibleRows,
    bool LocateLastSelected,
    int? MatchCount);
