using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.CodeGraph.Search;

namespace CSharpCodeAnalyst.DsmMatrix.Model;

/// <summary>
///     The elements that match a search text. Immutable, a new text creates a new result.
/// </summary>
/// <remarks>
///     Only the name of an element itself is searched, not its path. Otherwise everything inside a matching
///     assembly would match as well, although the matrix already shows where it belongs.
/// </remarks>
public sealed class DsmSearch
{
    private readonly Dictionary<DsmElement, int> _countInside = [];
    private readonly Dictionary<DsmElement, int> _indices = [];
    private readonly List<DsmElement> _matches = [];

    private DsmSearch()
    {
    }

    public static DsmSearch Empty { get; } = new();

    /// <summary>In the order of the matrix, containers before their content.</summary>
    public IReadOnlyList<DsmElement> Matches
    {
        get => _matches;
    }

    /// <param name="text">The syntax of <see cref="SearchExpressionFactory" />.</param>
    /// <param name="included">Restricts the search to these elements, null searches all of them.</param>
    public static DsmSearch Create(DsmModel model, string text, IReadOnlySet<DsmElement>? included = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Empty;
        }

        var search = new DsmSearch();
        var expression = SearchExpressionFactory.CreateSearchExpression(text, SearchExpressionFactory.TextSearchField.Name);
        search.AddMatches(model.Root, expression, included);
        return search;
    }

    public bool IsMatch(DsmElement element)
    {
        return _indices.ContainsKey(element);
    }

    /// <summary>The position in <see cref="Matches" />, or null if the element does not match.</summary>
    public int? FindIndex(DsmElement? element)
    {
        return element is not null && _indices.TryGetValue(element, out var index) ? index : null;
    }

    /// <summary>The number of matches below an element, not counting the element itself.</summary>
    public int CountInside(DsmElement element)
    {
        return _countInside.GetValueOrDefault(element);
    }

    private void AddMatches(DsmElement parent, IExpression expression, IReadOnlySet<DsmElement>? included)
    {
        foreach (var element in parent.Children)
        {
            if (included is not null && !included.Contains(element))
            {
                continue;
            }

            if (expression.Evaluate(ToCodeElement(element)))
            {
                AddMatch(element);
            }

            AddMatches(element, expression, included);
        }
    }

    private void AddMatch(DsmElement element)
    {
        _indices[element] = _matches.Count;
        _matches.Add(element);
        for (var ancestor = element.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            _countInside[ancestor] = CountInside(ancestor) + 1;
        }
    }

    /// <summary>
    ///     The search expressions work on code elements. A matrix from a DSI file has none, and merged namespaces
    ///     have another name than their code element, so what is searched is always built from the matrix.
    /// </summary>
    private static CodeElement ToCodeElement(DsmElement element)
    {
        var type = Enum.TryParse<CodeElementType>(element.TypeName, out var parsed) ? parsed : CodeElementType.Other;
        return new CodeElement(element.FullName, type, element.Name, element.FullName, null) { IsGenerated = element.IsGenerated };
    }
}
