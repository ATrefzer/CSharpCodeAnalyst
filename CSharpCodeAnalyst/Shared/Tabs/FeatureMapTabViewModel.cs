using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using CSharpCodeAnalyst.AnalyzerSdk.Contracts;
using CSharpCodeAnalyst.CodeGraph.Algorithms.FeatureMap;

namespace CSharpCodeAnalyst.Shared.Tabs;

/// <summary>
///     Dynamic tab view model for the Feature Map view (Macro-Map with Hop-Wave Spotlight,
///     2D Subway Swimlanes, and Expanding Trace Columns). Holds the current type-level model
///     and relays start-element requests from the tree or ribbon to the hosted WebView2 control.
/// </summary>
public sealed class FeatureMapTabViewModel : ITabViewModel
{
    public FeatureMapTabViewModel(
        string id,
        string title,
        FeatureMapModel model,
        CodeGraph.Graph.CodeGraph codeGraph,
        IPublisher publisher,
        Action activateCodeExplorerTab,
        string? initialStartTypeId = null)
    {
        Id = id;
        Title = title;
        Model = model;
        CodeGraph = codeGraph;
        Publisher = publisher;
        ActivateCodeExplorerTab = activateCodeExplorerTab;
        RequestedStartTypeId = initialStartTypeId;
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

    public FeatureMapModel Model { get; private set; }

    public CodeGraph.Graph.CodeGraph CodeGraph { get; private set; }

    public IPublisher Publisher { get; }

    public Action ActivateCodeExplorerTab { get; }

    public string? RequestedStartTypeId { get; private set; }

    public event Action? ModelUpdated;

    public event Action<string>? StartTypeRequested;

    public event PropertyChangedEventHandler? PropertyChanged;

    public void UpdateModel(FeatureMapModel model, CodeGraph.Graph.CodeGraph codeGraph, string? startTypeId = null)
    {
        Model = model;
        CodeGraph = codeGraph;
        if (startTypeId is not null)
        {
            RequestedStartTypeId = startTypeId;
        }

        ModelUpdated?.Invoke();
    }

    public void RequestStartType(string typeId)
    {
        RequestedStartTypeId = typeId;
        StartTypeRequested?.Invoke(typeId);
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
