using CSharpCodeAnalyst.Analyzers.EventRegistration.Presentation;
using CSharpCodeAnalyst.Analyzers.Resources;
using CSharpCodeAnalyst.AnalyzerSdk.Contracts;
using CSharpCodeAnalyst.AnalyzerSdk.Messages;
using CSharpCodeAnalyst.AnalyzerSdk.Notifications;
using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.Analyzers.EventRegistration;

/// <summary>
///     Finds imbalances between event registrations and un-registrations.
/// </summary>
public class Analyzer : IAnalyzer
{
    private readonly IPublisher _messaging;
    private readonly IUserNotification _userNotification;

    public Analyzer(IPublisher messaging, IUserNotification userNotification)
    {
        _messaging = messaging;
        _userNotification = userNotification;
    }

    public void Analyze(CodeGraph.Graph.CodeGraph graph)
    {
        var imbalances = FindImbalances(graph);

        if (imbalances.Count == 0)
        {
            _userNotification.ShowSuccess(Strings.Analyzer_EventRegistration_NoData);
            return;
        }

        var vm = new EventImbalancesViewModel(imbalances, _messaging);
        _messaging.Publish(new ShowTabularDataRequest(Id, Name, vm));
    }

    public string Name { get; } = Strings.Analyzer_EventRegistration_Label;
    public string Description { get; set; } = Strings.Analyzer_EventRegistration_Tooltip;

    public string Id { get; } = "EventRegistration";

    public string? GetPersistentData()
    {
        // EventRegistration analyzer has no persistent data
        return null;
    }

    public void SetPersistentData(string? data)
    {
        // EventRegistration analyzer has no persistent data
    }

    public bool IsDirty()
    {
        // This analyzer has no data.
        return false;
    }

    public event EventHandler? DataChanged;

    public static List<Result> FindImbalances(CodeGraph.Graph.CodeGraph originalGraph)
    {
        var relationships = originalGraph.GetAllRelationships().Where(r => r.Type == RelationshipType.Handles).ToHashSet();

        // Only handlers whose registration was tracked at all. The C# parser marks every Handles edge
        // with EventRegistration and/or EventUnregistration; a Handles edge without either comes from a
        // source where a missing unregistration is no leak - a Qt connection ends with its sender or
        // receiver (see DoxygenXmlConverter.AddSignalSlotRelationships).
        var mismatches = relationships.Where(IsTracked).Where(IsIncomplete);
        var imbalances = new List<Result>();

        foreach (var mismatch in mismatches)
        {
            // Assume imbalance
            var handler = originalGraph.Nodes[mismatch.SourceId];
            var target = originalGraph.Nodes[mismatch.TargetId];
            var locations = mismatch.SourceLocations;
            imbalances.Add(new Result(handler, target, locations));
        }

        return imbalances;

        bool IsTracked(Relationship r)
        {
            return r.HasAttribute(RelationshipAttribute.EventRegistration) || r.HasAttribute(RelationshipAttribute.EventUnregistration);
        }

        bool IsIncomplete(Relationship r)
        {
            return !(r.HasAttribute(RelationshipAttribute.EventUnregistration) && r.HasAttribute(RelationshipAttribute.EventRegistration));
        }
    }

    protected virtual void OnDataChanged()
    {
        DataChanged?.Invoke(this, EventArgs.Empty);
    }
}