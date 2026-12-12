using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using CSharpCodeAnalyst.AnalyzerSdk.Contracts;
using CSharpCodeAnalyst.CodeGraph.Algorithms.FeatureMap;

namespace CSharpCodeAnalyst.Shared.Tabs;

/// <summary>
///     Dynamic tab view model for the Feature Map view (Treemap Spotlight, 2D Subway Swimlanes,
///     and Expanding Trace Columns). Owns the <see cref="FeatureMapEngine" /> for the graph it was built
///     from; the tab is closed whenever the graph is replaced or refactored, so the engine never goes
///     stale. The exploration state (direction, hops, ...) lives in the web page.
/// </summary>
public sealed class FeatureMapTabViewModel : ITabViewModel
{
    public FeatureMapTabViewModel(
        string id,
        string title,
        FeatureMapEngine engine,
        CodeGraph.Graph.CodeGraph codeGraph,
        IPublisher publisher,
        Action activateCodeExplorerTab,
        string? initialStartTypeId = null)
    {
        Id = id;
        Title = title;
        Engine = engine;
        CodeGraph = codeGraph;
        Publisher = publisher;
        ActivateCodeExplorerTab = activateCodeExplorerTab;
        StartTypeId = initialStartTypeId;
    }

    public string Id { get; }

    public string Title
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            OnPropertyChanged();
        }
    }

    public ICommand? CloseCommand { get; set; }

    public FeatureMapEngine Engine { get; }

    public CodeGraph.Graph.CodeGraph CodeGraph { get; }

    public IPublisher Publisher { get; }

    public Action ActivateCodeExplorerTab { get; }

    /// <summary>
    ///     The start type requested from outside the page (tree context menu). Applied when the page
    ///     becomes ready, or immediately via <see cref="StartTypeRequested" /> when it already is.
    /// </summary>
    public string? StartTypeId { get; private set; }

    public event Action<string>? StartTypeRequested;

    public event PropertyChangedEventHandler? PropertyChanged;

    public void RequestStartType(string typeId)
    {
        StartTypeId = typeId;
        StartTypeRequested?.Invoke(typeId);
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
