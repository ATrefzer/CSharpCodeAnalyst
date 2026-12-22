using System.Collections.Concurrent;

namespace CSharpCodeAnalyst.CodeGraph.Declarations;

/// <summary>
///     Records which members implement or override a contract that is <b>not part of the analyzed
///     code</b> - a framework interface member (<c>ICommand.Execute</c>) or a base member from a
///     referenced assembly (<c>object.ToString</c>, <c>CSharpSyntaxVisitor.VisitGenericName</c>), keyed by
///     <see cref="Graph.CodeElement.Id" /> and valued with the contract's display name.
///     <para>
///         Such a member has no incoming reference anywhere in the graph - the caller is the framework -
///         so without this information it looks like dead code. The relationship model cannot carry the
///         fact: with external code excluded there is no element to point an <c>Overrides</c> edge at, and
///         with it included the edge is flattened to a <c>Uses</c> edge on the containing type, which is
///         indistinguishable from ordinary use of that type.
///     </para>
///     <para>
///         Kept beside the code graph rather than on <see cref="Graph.CodeElement" />, following
///         <see cref="Metrics.MetricStore" />: the graph model stays pure, the store is trivially optional
///         (an importer that knows nothing about this simply leaves it empty), and the shared
///         <see cref="Graph.CodeElement" /> type does not grow a field that only the C# parser ever fills.
///     </para>
///     <para>
///         Beside them the store carries the <see cref="InheritedImplementations" />: a contract that
///         <i>is</i> part of the analyzed code, but not known to the type declaring the implementation. In
///         <c>class Derived : Base, IRun</c> a call to <c>IRun.Run</c> can land in <c>Base.Run</c>, although
///         <c>Base</c> does not depend on <c>IRun</c>. An <c>Implements</c> edge would invent that
///         dependency, so the pair is recorded here. It is read where the
///         question is which code runs, not which code depends on which: the dead code analysis and the call
///         tracing of <see cref="Exploration.CodeGraphExplorer" />.
///     </para>
///     <para>
///         Filled from the parallel phase 2 of the parser, hence the concurrent dictionaries.
///     </para>
/// </summary>
public sealed class ExternalContractStore
{
    private readonly ConcurrentDictionary<string, string> _contracts = new();

    /// <summary>Value-less; a concurrent set does not exist in the BCL.</summary>
    private readonly ConcurrentDictionary<InheritedImplementation, byte> _inheritedImplementations = new();

    public IReadOnlyDictionary<string, string> Contracts => _contracts;

    /// <summary>The inherited members that satisfy an interface of a derived type - see the class remarks.</summary>
    public IReadOnlyCollection<InheritedImplementation> InheritedImplementations => _inheritedImplementations.Keys.ToList();

    public int Count => _contracts.Count;

    public bool IsEmpty => _contracts.IsEmpty && _inheritedImplementations.IsEmpty;

    /// <summary>
    ///     Records the contract for an element. A member can implement several external contracts; the
    ///     first one wins, because the store answers "is this member bound by code we cannot see" and one
    ///     example is enough to explain it.
    /// </summary>
    public void Add(string elementId, string contractName)
    {
        _contracts.TryAdd(elementId, contractName);
    }

    public string? TryGet(string elementId)
    {
        return _contracts.GetValueOrDefault(elementId);
    }

    public bool Contains(string elementId)
    {
        return _contracts.ContainsKey(elementId);
    }

    /// <summary>
    ///     Records that an inherited member satisfies an interface member of a derived type. Several derived
    ///     types may lead to the same pair of members, and one member may satisfy several interfaces.
    /// </summary>
    public void AddInheritedImplementation(string memberId, string contractMemberId, string implementingTypeId)
    {
        _inheritedImplementations.TryAdd(new InheritedImplementation(memberId, contractMemberId, implementingTypeId), 0);
    }

    public void Clear()
    {
        _contracts.Clear();
        _inheritedImplementations.Clear();
    }

    /// <summary>An independent copy, for a reader that must not see the store change.</summary>
    public ExternalContractStore Clone()
    {
        var clone = new ExternalContractStore();
        clone.LoadFrom(_contracts, _inheritedImplementations.Keys);
        return clone;
    }

    /// <summary>
    ///     Replaces the current contents. Used to refill the shared store after an import or when loading
    ///     a project.
    /// </summary>
    public void LoadFrom(IReadOnlyDictionary<string, string> contracts,
        IEnumerable<InheritedImplementation> inheritedImplementations)
    {
        Clear();
        foreach (var (id, contract) in contracts)
        {
            _contracts[id] = contract;
        }

        foreach (var implementation in inheritedImplementations)
        {
            _inheritedImplementations.TryAdd(implementation, 0);
        }
    }
}
