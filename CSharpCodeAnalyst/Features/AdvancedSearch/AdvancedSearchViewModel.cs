using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using CSharpCodeAnalyst.AnalyzerSdk.Messages;
using CSharpCodeAnalyst.AnalyzerSdk.Wpf;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.CodeGraph.Search;
using CSharpCodeAnalyst.Features.Refactoring;
using CSharpCodeAnalyst.Resources;
using CSharpCodeAnalyst.Shared.Messages;
using CSharpCodeAnalyst.Shared.Services;
using CSharpCodeAnalyst.Shared.Wpf;

namespace CSharpCodeAnalyst.Features.AdvancedSearch;

public sealed class AdvancedSearchViewModel : INotifyPropertyChanged, IDraggableCodeElementsProvider
{
    private readonly MessageBus _messaging;
    private readonly RefactoringService _refactoringService;
    private readonly DispatcherTimer _searchTimer;
    private IReadOnlyList<SearchItemViewModel> _allItems = [];
    private CodeGraph.Graph.CodeGraph? _codeGraph;
    private ObservableCollection<SearchItemViewModel> _filteredItems = [];
    private HashSet<SearchItemViewModel> _filteredSet = [];
    private CancellationTokenSource? _searchCts;
    private long _searchGeneration;
    private string _searchStatusText = string.Empty;
    private string _searchText = string.Empty;
    private int _selectedCount;
    private bool _showSelectedOnly;
    private int _visibleSelectedCount;

    public AdvancedSearchViewModel(MessageBus messaging, RefactoringService refactoringService)
    {
        _messaging = messaging;
        _refactoringService = refactoringService;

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
        if (message is RelationshipsDeleted)
        {
            // Edges changed, nodes did not — preserve selections and current filter untouched.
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
        var filtered = ComputeFiltered(_allItems, _searchText, _showSelectedOnly, ExpressionFactory, CancellationToken.None);
        CommitFilteredItems(filtered);
    }

    public void LoadCodeGraph(CodeGraph.Graph.CodeGraph codeGraph)
    {
        CancelActiveSearch();
        _codeGraph = codeGraph;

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

    private void BuildFlatList(HashSet<string>? preservedSelection)
    {
        if (_codeGraph == null)
        {
            _allItems = [];
            _selectedCount = 0;
            OnPropertyChanged(nameof(AllItems));
            return;
        }

        var items = new List<SearchItemViewModel>(_codeGraph.Nodes.Count);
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
        }

        _allItems = items;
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

        var itemsSnapshot = _allItems;
        var searchText = _searchText;
        var showSelectedOnly = _showSelectedOnly;
        var expressionFactory = ExpressionFactory;

        try
        {
            var filtered = await Task.Run(
                () => ComputeFiltered(itemsSnapshot, searchText, showSelectedOnly, expressionFactory, ct),
                ct);

            if (ct.IsCancellationRequested || generation != _searchGeneration)
            {
                return;
            }

            CommitFilteredItems(filtered);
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

    private static IReadOnlyList<SearchItemViewModel> ComputeFiltered(
        IReadOnlyList<SearchItemViewModel> items,
        string searchText,
        bool showSelectedOnly,
        Func<string, IExpression>? expressionFactory,
        CancellationToken ct)
    {
        var hasText = !string.IsNullOrWhiteSpace(searchText);
        if (!hasText && !showSelectedOnly)
        {
            return items;
        }

        var expr = hasText
            ? (expressionFactory != null ? expressionFactory(searchText) : SearchExpressionFactory.CreateSearchExpression(searchText))
            : null;

        var filtered = new List<SearchItemViewModel>();
        for (var i = 0; i < items.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            var item = items[i];
            if (showSelectedOnly && !item.IsSelected)
            {
                continue;
            }

            if (expr != null && !expr.Evaluate(item.CodeElement))
            {
                continue;
            }

            filtered.Add(item);
        }

        return filtered;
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

        if (hasTextFilter || (_showSelectedOnly && _filteredItems.Count == 0))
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
