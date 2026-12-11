using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using CSharpCodeAnalyst.AnalyzerSdk.Contracts;
using CSharpCodeAnalyst.CodeGraph.Algorithms.FeatureMap;

namespace CSharpCodeAnalyst.Shared.Tabs;

/// <summary>
///     Dynamic tab view model for the Feature Map view (Treemap Spotlight, 2D Subway Swimlanes,
///     and Expanding Trace Columns). Owns the <see cref="FeatureMapEngine" /> and current query
///     state so future contextual ribbon controls can bind directly to this view model.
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
        CurrentQuery = new FeatureMapQuery(initialStartTypeId);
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

    public FeatureMapEngine Engine { get; private set; }

    public CodeGraph.Graph.CodeGraph CodeGraph { get; private set; }

    public IPublisher Publisher { get; }

    public Action ActivateCodeExplorerTab { get; }

    public FeatureMapQuery CurrentQuery { get; private set; }

    public event Action? ModelUpdated;

    public event Action<string>? StartTypeRequested;

    public event PropertyChangedEventHandler? PropertyChanged;

    public void UpdateEngine(FeatureMapEngine engine, CodeGraph.Graph.CodeGraph codeGraph, string? startTypeId = null)
    {
        Engine = engine;
        CodeGraph = codeGraph;
        CurrentQuery = new FeatureMapQuery(startTypeId);
        ModelUpdated?.Invoke();
    }

    public void UpdateQuery(FeatureMapQuery query)
    {
        CurrentQuery = query;
    }

    public void RequestStartType(string typeId)
    {
        CurrentQuery = CurrentQuery with { StartTypeId = typeId };
        StartTypeRequested?.Invoke(typeId);
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
