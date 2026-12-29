using System.ComponentModel;
using System.Windows.Input;
using System.Windows.Threading;
using CSharpCodeAnalyst.AnalyzerSdk.Wpf;
using CSharpCodeAnalyst.CodeGraph.Search;
using CSharpCodeAnalyst.Resources;

namespace CSharpCodeAnalyst.Features.Graph;

public sealed class GraphSearchViewModel : INotifyPropertyChanged
{
    private readonly GraphViewState _state;
    private readonly DispatcherTimer _searchTimer;



    private string _searchText;

    public GraphSearchViewModel(GraphViewState state)
    {
        _state = state;
        _searchText = string.Empty;
        ClearSearchCommand = new WpfCommand(ClearSearch);

        // Re-run the search when the graph changes (render-agnostic; shared by both views).
        _state.Changed += OnStateChanged;

        // Initialize debounce timer for search
        _searchTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(300) // 300ms debounce
        };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            ExecuteSearchInternal();
        };
    }



    public string SearchText
    {
        get => _searchText;
        set
        {
            if (_searchText != value)
            {
                _searchText = value;
                OnPropertyChanged(nameof(SearchText));
                // Execute search with debouncing
                _searchTimer.Stop();
                _searchTimer.Start();
            }
        }
    }

    public ICommand ClearSearchCommand { get; }

    /// <summary>The number of matches, or empty while nothing is searched.</summary>
    public string SearchResultText
    {
        get;
        private set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged(nameof(SearchResultText));
            }
        }
    } = string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnStateChanged()
    {
        // Re-execute search against the new graph if we have search text.
        if (!string.IsNullOrWhiteSpace(_searchText))
        {
            ExecuteSearchInternal();
        }
    }

    public void ClearSearch()
    {
        SearchText = string.Empty;
        SearchResultText = string.Empty;
        _state.ClearSearchHighlights();
    }

    private void ExecuteSearchInternal()
    {
        if (string.IsNullOrWhiteSpace(SearchText))
        {
            SearchResultText = string.Empty;
            _state.ClearSearchHighlights();
            return;
        }

        // Like all views that show the hierarchy. With the path everything inside a matching container would match
        // as well. The advanced search is for paths.
        var root = SearchExpressionFactory.CreateSearchExpression(SearchText, SearchExpressionFactory.TextSearchField.Name);
        var matchingNodeIds = new List<string>();

        var nodes = _state.CodeGraph.Nodes;
        foreach (var node in nodes.Values)
        {
            if (root.Evaluate(node))
            {
                matchingNodeIds.Add(node.Id);
            }
        }

        _state.SetSearchHighlights(matchingNodeIds);
        SearchResultText = matchingNodeIds.Count switch
        {
            0 => Strings.TreeSearch_NoMatches,
            1 => Strings.TreeSearch_OneMatch,
            _ => string.Format(Strings.TreeSearch_MatchesCount, matchingNodeIds.Count)
        };
    }

    private void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}