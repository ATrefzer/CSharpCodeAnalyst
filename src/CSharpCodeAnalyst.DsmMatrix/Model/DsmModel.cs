namespace CSharpCodeAnalyst.DsmMatrix.Model;

/// <summary>
///     The data behind the matrix: a hierarchy of elements, sorted so that dependencies fall below the
///     diagonal, and the dependency weight between any two of them. Immutable, built by
///     <see cref="DsmModelBuilder" />.
/// </summary>
public sealed class DsmModel
{
    private static readonly IReadOnlyDictionary<DsmElement, int> NoProviders = new Dictionary<DsmElement, int>();

    /// <summary>
    ///     Consumer to provider to weight. Sparse: only pairs that depend on each other have an entry, which
    ///     is what keeps large matrices cheap.
    /// </summary>
    private readonly IReadOnlyDictionary<DsmElement, Dictionary<DsmElement, int>> _weights;

    internal DsmModel(DsmElement root, IReadOnlyDictionary<DsmElement, Dictionary<DsmElement, int>> weights)
    {
        Root = root;
        _weights = weights;
    }

    /// <summary>The artificial element above everything else. It has no dependencies of its own.</summary>
    public DsmElement Root { get; }

    /// <summary>
    ///     Everything <paramref name="consumer" /> or one of its descendants uses, with the weight.
    /// </summary>
    public IReadOnlyDictionary<DsmElement, int> GetProviders(DsmElement consumer)
    {
        return _weights.TryGetValue(consumer, out var providers) ? providers : NoProviders;
    }

    /// <summary>
    ///     How many dependencies lead from <paramref name="consumer" /> to <paramref name="provider" />,
    ///     counting everything inside the two. Zero when one contains the other.
    /// </summary>
    public int GetWeight(DsmElement consumer, DsmElement provider)
    {
        return GetProviders(consumer).GetValueOrDefault(provider);
    }
}
