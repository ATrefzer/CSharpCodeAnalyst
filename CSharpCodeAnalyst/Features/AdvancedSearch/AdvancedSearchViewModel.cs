using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using CSharpCodeAnalyst.AnalyzerSdk.Messages;
using CSharpCodeAnalyst.AnalyzerSdk.Wpf;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.CodeGraph.Metrics;
using CSharpCodeAnalyst.CodeGraph.Queries;
using CSharpCodeAnalyst.CodeGraph.Search;
using CSharpCodeAnalyst.Features.Refactoring;
using CSharpCodeAnalyst.Resources;
using CSharpCodeAnalyst.Shared.Messages;
using CSharpCodeAnalyst.Shared.Services;
using CSharpCodeAnalyst.Shared.Wpf;

namespace CSharpCodeAnalyst.Features.AdvancedSearch;

public sealed class AdvancedSearchViewModel : INotifyPropertyChanged, IDraggableCodeElementsProvider
{
    private readonly IReadOnlyList<ICodeGraphQuery> _availableQueries;
    private readonly ICodeGraphQuery _defaultQuery;
    private readonly MessageBus _messaging;
    private readonly MetricStore? _metricStore;
    private readonly Dictionary<string, CodeQueryResult> _queryCache = new(StringComparer.Ordinal);
    private readonly RefactoringService _refactoringService;
    private readonly DispatcherTimer _searchTimer;
    private IReadOnlyList<SearchItemViewModel> _allItems = [];
    private CodeGraph.Graph.CodeGraph? _codeGraph;
    private ObservableCollection<SearchItemViewModel> _filteredItems = [];
    private HashSet<SearchItemViewModel> _filteredSet = [];
    private Dictionary<string, SearchItemViewModel> _itemsById = new(StringComparer.Ordinal);
    private string? _queryNotice;
    private CancellationTokenSource? _searchCts;
    private long _searchGeneration;
    private string _searchStatusText = string.Empty;
    private string _searchText = string.Empty;
    private int _selectedCount;
    private ICodeGraphQuery _selectedQuery;
    private bool _showSelectedOnly;
    private int _visibleSelectedCount;

    public AdvancedSearchViewModel(
        MessageBus messaging,
        RefactoringService refactoringService,
        MetricStore? metricStore = null,
        IReadOnlyList<ICodeGraphQuery>? queries = null)
    {
        _messaging = messaging;
        _refactoringService = refactoringService;
        _metricStore = metricStore;
        _availableQueries = queries is { Count: > 0 } ? queries : CodeGraphQueryRegistry.CreateDefaultQueries();
        _defaultQuery = _availableQueries.FirstOrDefault(q => q.Id == AllElementsQuery.QueryId) ?? _availableQueries[0];
        _selectedQuery = _defaultQuery;

        // Initialize debounce timer for search
        _searchTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(300) // 300ms debounce
        };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            _ = ExecuteSearchAsync();
        };

        SearchCommand = new WpfCommand(() =>
        {
            _searchTimer.Stop();
            _ = ExecuteSearchAsync();
        });
        ClearSearchCommand = new WpfCommand(() => _ = ClearSearchAsync());
        ResetQueryCommand = new WpfCommand(ResetQuery, () => IsQueryActive);
        AddSelectedToGraphCommand = new WpfCommand(AddSelectedToGraph, HasAnySelection);
        AddSelectedToGraphCollapsedCommand = new WpfCommand(AddSelectedToGraphCollapsed, HasAnySelection);
        CopyToClipboardCommand = new WpfCommand<SearchItemViewModel>(OnCopyToClipboard);
        PreviewCodeCommand = new WpfCommand<SearchItemViewModel>(PreviewCode, CanPreviewCode);
        JumpToCodeCommand = new WpfCommand<SearchItemViewModel>(JumpToCode, CanJumpToCode);
        FindInTreeCommand = new WpfCommand<SearchItemViewModel>(FindInTree, CanFindInTree);
        SelectAllCommand = new WpfCommand(SelectAll);
        DeselectAllCommand = new WpfCommand(DeselectAll);
        DeselectAllEverywhereCommand = new WpfCommand(DeselectAllEverywhere);

        SetMovementTargetCommand = new WpfCommand<SearchItemViewModel>(RefactoringSetMovementTarget, RefactoringCanSetMovementTarget);
        MoveSelectedCommand = new WpfCommand(RefactoringMoveCodeElement, RefactoringCanMoveCodeElement);
    }

    /// <summary>
    ///     Optional test seam to override how search text is compiled into an <see cref="IExpression" />.
    /// </summary>
    internal Func<string, IExpression>? ExpressionFactory { get; set; }

    public IReadOnlyList<ICodeGraphQuery> AvailableQueries => _availableQueries;

    public ICodeGraphQuery SelectedQuery
    {
        get => _selectedQuery;
        set
        {
            if (value == null || ReferenceEquals(_selectedQuery, value))
            {
                return;
            }

            _selectedQuery = value;
            NotifyQuerySelectionChanged();
            _searchTimer.Stop();
            _ = ExecuteSearchAsync();
        }
    }

    public bool IsQueryActive => _selectedQuery.Id != AllElementsQuery.QueryId;

    public bool HasQueryDetails => !string.IsNullOrEmpty(_selectedQuery.DetailsHeader);

    public string QueryDetailsHeader => _selectedQuery.DetailsHeader ?? string.Empty;

    public string SelectedQueryDescription => _selectedQuery.Description;

    public IReadOnlyList<SearchItemViewModel> AllItems => _allItems;

    public ObservableCollection<SearchItemViewModel> FilteredItems
    {
        get => _filteredItems;
        private set
        {
            _filteredItems = value;
            OnPropertyChanged(nameof(FilteredItems));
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
            // Execute search with debouncing
            _searchTimer.Stop();
            _searchTimer.Start();
        }
    }

    public bool ShowSelectedOnly
    {
        get => _showSelectedOnly;
        set
        {
            if (_showSelectedOnly == value)
            {
                return;
            }

            _showSelectedOnly = value;
            OnPropertyChanged(nameof(ShowSelectedOnly));
            OnPropertyChanged(nameof(ShowSelectedOnlyToggle));
            OnPropertyChanged(nameof(ShowStatusBar));
            _searchTimer.Stop();
            _ = ExecuteSearchAsync();
        }
    }

    public int SelectedCount => _selectedCount;

    public int HiddenSelectedCount => Math.Max(0, _selectedCount - _visibleSelectedCount);

    public bool HasSelection => _selectedCount > 0;

    public bool ShowSelectedOnlyToggle => _selectedCount > 0 || _showSelectedOnly;

    public bool ShowStatusBar => !string.IsNullOrEmpty(_searchStatusText) || ShowSelectedOnlyToggle;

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
            OnPropertyChanged(nameof(ShowStatusBar));
        }
    }

    public string AddSelectedButtonLabel =>
        _selectedCount > 0
            ? string.Format(Strings.AddSelectedToGraphCount_Label, _selectedCount)
            : Strings.AddSelectedToGraph_Label;

    public ICommand SearchCommand { get; }
    public ICommand ClearSearchCommand { get; }
    public ICommand ResetQueryCommand { get; }
    public ICommand AddSelectedToGraphCommand { get; }
    public ICommand AddSelectedToGraphCollapsedCommand { get; }
    public ICommand CopyToClipboardCommand { get; }
    public ICommand PreviewCodeCommand { get; }
    public ICommand JumpToCodeCommand { get; }
    public ICommand FindInTreeCommand { get; }
    public ICommand SelectAllCommand { get; }
    public ICommand DeselectAllCommand { get; }
    public ICommand DeselectAllEverywhereCommand { get; }
    public ICommand SetMovementTargetCommand { get; }
    public ICommand MoveSelectedCommand { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<CodeElement> GetDraggableCodeElements(CodeElement draggedElement)
    {
        for (var i = 0; i < _allItems.Count; i++)
        {
            if (ReferenceEquals(_allItems[i].CodeElement, draggedElement))
            {
                if (_allItems[i].IsSelected)
                {
                    var selected = GetSelectedCodeElements();
                    if (selected.Count > 0)
                    {
                        return selected;
                    }
                }

                break;
            }
        }

        return [draggedElement];
    }

    private bool HasAnySelection()
    {
        return _selectedCount > 0;
    }

    private bool RefactoringCanSetMovementTarget(SearchItemViewModel vm)
    {
        return _refactoringService.CanSetMovementTarget(vm.CodeElement?.Id);
    }

    private bool RefactoringCanMoveCodeElement()
    {
        if (_selectedCount == 0)
        {
            return false;
        }

        var ids = GetSelectedCodeElements().Select(e => e.Id).ToHashSet();
        return _refactoringService.CanMoveCodeElements(ids);
    }

    private void RefactoringMoveCodeElement()
    {
        var elementIds = GetSelectedCodeElements().Select(e => e.Id).ToHashSet();
        if (elementIds.Count > 0)
        {
            _refactoringService.MoveCodeElements(elementIds);
        }
    }

    public string GetRefactoringNewMoveParent()
    {
        var target = _refactoringService.GetMovementTarget();
        return target?.Name != null ? target.Name : string.Empty;
    }

    private void RefactoringSetMovementTarget(SearchItemViewModel vm)
    {
        _refactoringService.SetMovementTarget(vm.CodeElement?.Id);
    }

    private static void OnCopyToClipboard(SearchItemViewModel item)
    {
        var text = item.CodeElement?.FullName;
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        Clipboard.SetText(text);
    }

    private static bool CanPreviewCode(SearchItemViewModel? vm)
    {
        return SourceLocationNavigator.CanPreview(vm?.CodeElement);
    }

    private void PreviewCode(SearchItemViewModel? vm)
    {
        if (vm?.CodeElement is { } element && SourceLocationNavigator.CanPreview(element))
        {
            _messaging.Publish(new PreviewCodeRequest($"{element.ElementType}: {element.Name}", element.SourceLocations));
        }
    }

    private static bool CanJumpToCode(SearchItemViewModel? vm)
    {
        return SourceLocationNavigator.CanJump(vm?.CodeElement);
    }

    private static void JumpToCode(SearchItemViewModel? vm)
    {
        if (vm?.CodeElement is { } element)
        {
            SourceLocationNavigator.JumpTo(element);
        }
    }

    private static bool CanFindInTree(SearchItemViewModel? vm)
    {
        return vm?.CodeElement != null;
    }

    private void FindInTree(SearchItemViewModel? vm)
    {
        if (vm?.CodeElement is { } element)
        {
            _messaging.Publish(new LocateInTreeRequest(element.Id));
        }
    }

    public void HandleCodeGraphRefactored(CodeGraphRefactored message)
    {
        _queryCache.Clear();

        if (message is RelationshipsDeleted)
        {
            if (!IsQueryActive)
            {
                // Edges changed, nodes did not — preserve selections and current filter untouched.
                return;
            }

            CancelActiveSearch();
            var recomputed = ComputeSearchResult(
                _codeGraph,
                _metricStore,
                _selectedQuery,
                cachedQueryResult: null,
                _allItems,
                _itemsById,
                _searchText,
                _showSelectedOnly,
                ExpressionFactory,
                CancellationToken.None);
            CommitSearchResult(recomputed, _codeGraph, _selectedQuery);
            return;
        }

        CancelActiveSearch();
        _codeGraph = message.Graph;

        var preservedSelection = new HashSet<string>();
        for (var i = 0; i < _allItems.Count; i++)
        {
            if (_allItems[i] is { IsSelected: true, CodeElement: { } element })
            {
                preservedSelection.Add(element.Id);
            }
        }

        BuildFlatList(preservedSelection);
        var computed = ComputeSearchResult(
            _codeGraph,
            _metricStore,
            _selectedQuery,
            cachedQueryResult: null,
            _allItems,
            _itemsById,
            _searchText,
            _showSelectedOnly,
            ExpressionFactory,
            CancellationToken.None);
        CommitSearchResult(computed, _codeGraph, _selectedQuery);
    }

    public void LoadCodeGraph(CodeGraph.Graph.CodeGraph codeGraph)
    {
        CancelActiveSearch();
        _queryCache.Clear();
        _codeGraph = codeGraph;
        _queryNotice = null;

        if (!ReferenceEquals(_selectedQuery, _defaultQuery))
        {
            _selectedQuery = _defaultQuery;
            NotifyQuerySelectionChanged();
        }

        if (_searchText.Length > 0)
        {
            _searchText = string.Empty;
            OnPropertyChanged(nameof(SearchText));
        }

        if (_showSelectedOnly)
        {
            _showSelectedOnly = false;
            OnPropertyChanged(nameof(ShowSelectedOnly));
        }

        BuildFlatList(preservedSelection: null);
        CommitFilteredItems(_allItems);
    }

    private void ResetQuery()
    {
        SelectedQuery = _defaultQuery;
    }

    private void NotifyQuerySelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedQuery));
        OnPropertyChanged(nameof(IsQueryActive));
        OnPropertyChanged(nameof(HasQueryDetails));
        OnPropertyChanged(nameof(QueryDetailsHeader));
        OnPropertyChanged(nameof(SelectedQueryDescription));
        WpfCommand.RaiseCanExecuteChanged();
    }

    private void BuildFlatList(HashSet<string>? preservedSelection)
    {
        if (_codeGraph == null)
        {
            _allItems = [];
            _itemsById = new Dictionary<string, SearchItemViewModel>(StringComparer.Ordinal);
            _selectedCount = 0;
            OnPropertyChanged(nameof(AllItems));
            return;
        }

        var items = new List<SearchItemViewModel>(_codeGraph.Nodes.Count);
        var itemsById = new Dictionary<string, SearchItemViewModel>(_codeGraph.Nodes.Count, StringComparer.Ordinal);
        var selectedCount = 0;

        foreach (var node in _codeGraph.Nodes.Values.OrderBy(n => n.FullName))
        {
            var item = new SearchItemViewModel(OnItemSelectionChanged)
            {
                Name = node.Name,
                Type = node.ElementType.ToString(),
                FullPath = node.FullName,
                CodeElement = node
            };

            if (preservedSelection != null && preservedSelection.Contains(node.Id))
            {
                item.SetSelectedSilent(true);
                selectedCount++;
            }

            items.Add(item);
            itemsById[node.Id] = item;
        }

        _allItems = items;
        _itemsById = itemsById;
        _selectedCount = selectedCount;
        OnPropertyChanged(nameof(AllItems));
    }

    private void OnItemSelectionChanged(SearchItemViewModel item, bool isSelected)
    {
        _selectedCount += isSelected ? 1 : -1;
        if (_filteredSet.Contains(item))
        {
            _visibleSelectedCount += isSelected ? 1 : -1;
        }

        NotifySelectionAndStatusChanged();
    }

    private void CancelActiveSearch()
    {
        _searchTimer.Stop();
        _searchGeneration++;
        _searchCts?.Cancel();
        _searchCts = null;
    }

    public async Task ExecuteSearchAsync()
    {
        _searchTimer.Stop();
        _searchCts?.Cancel();
        var generation = ++_searchGeneration;

        using var cts = new CancellationTokenSource();
        _searchCts = cts;
        var ct = cts.Token;

        var graphSnapshot = _codeGraph;
        var metricStore = _metricStore;
        var querySnapshot = _selectedQuery;
        var cachedQueryResult = querySnapshot.Id != AllElementsQuery.QueryId &&
                                _queryCache.TryGetValue(querySnapshot.Id, out var cached)
            ? cached
            : null;
        var itemsSnapshot = _allItems;
        var itemsByIdSnapshot = _itemsById;
        var searchText = _searchText;
        var showSelectedOnly = _showSelectedOnly;
        var expressionFactory = ExpressionFactory;

        try
        {
            var computed = await Task.Run(
                () => ComputeSearchResult(
                    graphSnapshot,
                    metricStore,
                    querySnapshot,
                    cachedQueryResult,
                    itemsSnapshot,
                    itemsByIdSnapshot,
                    searchText,
                    showSelectedOnly,
                    expressionFactory,
                    ct),
                ct);

            if (ct.IsCancellationRequested || generation != _searchGeneration)
            {
                return;
            }

            CommitSearchResult(computed, graphSnapshot, querySnapshot);
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer input or graph load.
        }
        finally
        {
            if (ReferenceEquals(_searchCts, cts))
            {
                _searchCts = null;
            }
        }
    }

    private static ComputedSearchResult ComputeSearchResult(
        CodeGraph.Graph.CodeGraph? graph,
        MetricStore? metricStore,
        ICodeGraphQuery query,
        CodeQueryResult? cachedQueryResult,
        IReadOnlyList<SearchItemViewModel> allItems,
        IReadOnlyDictionary<string, SearchItemViewModel> itemsById,
        string searchText,
        bool showSelectedOnly,
        Func<string, IExpression>? expressionFactory,
        CancellationToken ct)
    {
        var hasText = !string.IsNullOrWhiteSpace(searchText);
        var expr = hasText
            ? (expressionFactory != null ? expressionFactory(searchText) : SearchExpressionFactory.CreateSearchExpression(searchText))
            : null;

        if (query.Id == AllElementsQuery.QueryId)
        {
            if (!hasText && !showSelectedOnly)
            {
                return new ComputedSearchResult(allItems, null, null, null);
            }

            var filteredAll = new List<SearchItemViewModel>();
            for (var i = 0; i < allItems.Count; i++)
            {
                ct.ThrowIfCancellationRequested();

                var item = allItems[i];
                if (showSelectedOnly && !item.IsSelected)
                {
                    continue;
                }

                if (expr != null && !expr.Evaluate(item.CodeElement))
                {
                    continue;
                }

                filteredAll.Add(item);
            }

            return new ComputedSearchResult(filteredAll, null, null, null);
        }

        if (graph == null)
        {
            return new ComputedSearchResult([], null, null, null);
        }

        var queryResult = cachedQueryResult ?? query.Execute(new CodeQueryContext(graph, metricStore), ct);
        var filtered = new List<SearchItemViewModel>(queryResult.Matches.Count);
        var detailsUpdates = new List<(SearchItemViewModel Item, string Details, double SortValue)>(queryResult.Matches.Count);

        for (var i = 0; i < queryResult.Matches.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            var match = queryResult.Matches[i];
            if (!itemsById.TryGetValue(match.Element.Id, out var item))
            {
                continue;
            }

            if (showSelectedOnly && !item.IsSelected)
            {
                continue;
            }

            if (expr != null && !expr.Evaluate(item.CodeElement))
            {
                continue;
            }

            filtered.Add(item);
            detailsUpdates.Add((item, match.Details, match.SortValue));
        }

        return new ComputedSearchResult(filtered, queryResult, detailsUpdates, queryResult.Notice);
    }

    private void CommitSearchResult(
        ComputedSearchResult computed,
        CodeGraph.Graph.CodeGraph? graphSnapshot,
        ICodeGraphQuery querySnapshot)
    {
        if (computed.QueryResult != null && ReferenceEquals(graphSnapshot, _codeGraph))
        {
            _queryCache[querySnapshot.Id] = computed.QueryResult;
        }

        if (computed.DetailsUpdates != null)
        {
            for (var i = 0; i < computed.DetailsUpdates.Count; i++)
            {
                var (item, details, sortValue) = computed.DetailsUpdates[i];
                item.SetQueryInfo(details, sortValue);
            }
        }

        _queryNotice = computed.Notice;
        CommitFilteredItems(computed.Items);
    }

    private void CommitFilteredItems(IReadOnlyList<SearchItemViewModel> filtered)
    {
        var set = new HashSet<SearchItemViewModel>(filtered.Count);
        var visibleSelected = 0;
        for (var i = 0; i < filtered.Count; i++)
        {
            var item = filtered[i];
            set.Add(item);
            if (item.IsSelected)
            {
                visibleSelected++;
            }
        }

        _filteredSet = set;
        _visibleSelectedCount = visibleSelected;
        FilteredItems = new ObservableCollection<SearchItemViewModel>(filtered);
        NotifySelectionAndStatusChanged();
    }

    public Task ClearSearchAsync()
    {
        _searchTimer.Stop();
        if (_searchText.Length > 0)
        {
            _searchText = string.Empty;
            OnPropertyChanged(nameof(SearchText));
        }

        return ExecuteSearchAsync();
    }

    private void SelectAll()
    {
        for (var i = 0; i < _filteredItems.Count; i++)
        {
            var item = _filteredItems[i];
            if (!item.IsSelected)
            {
                item.SetSelectedSilent(true);
                _selectedCount++;
                _visibleSelectedCount++;
            }
        }

        NotifySelectionAndStatusChanged();
    }

    private void DeselectAll()
    {
        for (var i = 0; i < _filteredItems.Count; i++)
        {
            var item = _filteredItems[i];
            if (item.IsSelected)
            {
                item.SetSelectedSilent(false);
                _selectedCount--;
                _visibleSelectedCount--;
            }
        }

        NotifySelectionAndStatusChanged();
    }

    /// <summary>
    ///     Clears the selection of all items, also the ones currently filtered out.
    ///     Without this the user cannot get rid of a selection made before refining the search.
    /// </summary>
    private void DeselectAllEverywhere()
    {
        for (var i = 0; i < _allItems.Count; i++)
        {
            if (_allItems[i].IsSelected)
            {
                _allItems[i].SetSelectedSilent(false);
            }
        }

        _selectedCount = 0;
        _visibleSelectedCount = 0;

        if (_showSelectedOnly)
        {
            CommitFilteredItems([]);
        }
        else
        {
            NotifySelectionAndStatusChanged();
        }
    }

    private void NotifySelectionAndStatusChanged()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HiddenSelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(ShowSelectedOnlyToggle));
        OnPropertyChanged(nameof(AddSelectedButtonLabel));
        SearchStatusText = BuildSearchStatusText();
        OnPropertyChanged(nameof(ShowStatusBar));
        WpfCommand.RaiseCanExecuteChanged();
    }

    private string BuildSearchStatusText()
    {
        var hasTextFilter = !string.IsNullOrWhiteSpace(_searchText);
        var parts = new List<string>(2);

        if (!string.IsNullOrEmpty(_queryNotice) && _filteredItems.Count == 0 && !hasTextFilter && !_showSelectedOnly)
        {
            parts.Add(_queryNotice);
        }
        else if (hasTextFilter || IsQueryActive || (_showSelectedOnly && _filteredItems.Count == 0))
        {
            var matchPart = _filteredItems.Count switch
            {
                0 => Strings.AdvancedSearch_NoMatches,
                1 => Strings.AdvancedSearch_OneMatch,
                var count => string.Format(Strings.AdvancedSearch_MatchesCount, count)
            };
            parts.Add(matchPart);
        }

        if (_selectedCount > 0)
        {
            var hidden = HiddenSelectedCount;
            var selectedPart = hidden > 0
                ? string.Format(Strings.AdvancedSearch_SelectedWithHidden, _selectedCount, hidden)
                : string.Format(Strings.AdvancedSearch_SelectedCount, _selectedCount);
            parts.Add(selectedPart);
        }

        return string.Join(" · ", parts);
    }

    private sealed record ComputedSearchResult(
        IReadOnlyList<SearchItemViewModel> Items,
        CodeQueryResult? QueryResult,
        List<(SearchItemViewModel Item, string Details, double SortValue)>? DetailsUpdates,
        string? Notice);

    private void AddSelectedToGraph()
    {
        AddSelectedToGraphInternal(false);
    }

    private void AddSelectedToGraphCollapsed()
    {
        AddSelectedToGraphInternal(true);
    }

    private void AddSelectedToGraphInternal(bool addCollapsed)
    {
        var codeElements = GetSelectedCodeElements();

        if (codeElements.Count > 0)
        {
            _messaging.Publish(new AddNodeToGraphRequest(codeElements, addCollapsed));
        }
    }

    /// <summary>
    ///     Gets selected code elements from all items, including the
    ///     currently non-visible.
    /// </summary>
    private List<CodeElement> GetSelectedCodeElements()
    {
        var result = new List<CodeElement>(_selectedCount);
        for (var i = 0; i < _allItems.Count; i++)
        {
            if (_allItems[i] is { IsSelected: true, CodeElement: { } element })
            {
                result.Add(element);
            }
        }

        return result;
    }

    private void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
