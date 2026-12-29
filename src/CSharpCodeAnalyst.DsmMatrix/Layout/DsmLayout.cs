using CSharpCodeAnalyst.DsmMatrix.Model;

namespace CSharpCodeAnalyst.DsmMatrix.Layout;

/// <summary>A populated cell. The row it belongs to is the provider, the column is the consumer.</summary>
public readonly record struct DsmCell(int Column, int Weight, bool IsCyclic);

/// <summary>
///     An element in the row header. A collapsed element covers its own row, an expanded one is a vertical strip
///     next to the rows of its descendants.
/// </summary>
public sealed record DsmHeader(DsmElement Element, int FirstRow, int RowCount, bool IsExpanded, bool IsExpandable);

/// <summary>
///     What the matrix shows for one state of expansion and filter. Row and column <c>i</c> always stand for the
///     same element. Immutable and replaced as a whole, so nobody can see a half updated state.
/// </summary>
/// <remarks>
///     Everything is sparse. A matrix of n rows has n * n cells, but only the populated ones and the diagonal
///     blocks carry information.
/// </remarks>
public sealed class DsmLayout
{
    private readonly List<List<DsmCell>> _cells = [];
    private readonly Dictionary<DsmElement, DsmHeader> _headersByElement = [];
    private readonly List<DsmHeader> _headers = [];
    private readonly List<DsmHeader> _rows = [];

    private DsmLayout()
    {
    }

    /// <summary>Number of rows, which is also the number of columns.</summary>
    public int Size
    {
        get => _rows.Count;
    }

    /// <summary>The collapsed elements, one per row and column.</summary>
    public IReadOnlyList<DsmHeader> Rows
    {
        get => _rows;
    }

    /// <summary>
    ///     All visible elements, containers before their content. An expanded element below the root is also a
    ///     shaded block on the diagonal, and this order draws inner blocks on top of outer ones.
    /// </summary>
    public IReadOnlyList<DsmHeader> Headers
    {
        get => _headers;
    }

    /// <param name="expanded">The elements whose children are shown instead of themselves.</param>
    /// <param name="included">Restricts the matrix to these elements, null shows all of them.</param>
    public static DsmLayout Create(DsmModel model, IReadOnlySet<DsmElement> expanded, IReadOnlySet<DsmElement>? included = null)
    {
        var layout = new DsmLayout();
        if (model.Root.Children.Count > 0)
        {
            layout.AddHeader(model.Root, expanded, included);
            layout.AddCells(model);
        }

        return layout;
    }

    /// <summary>The populated cells of a row, sorted by column.</summary>
    public IReadOnlyList<DsmCell> GetCells(int row)
    {
        return _cells[row];
    }

    /// <summary>The header of an element, or null if the element is not visible.</summary>
    public DsmHeader? FindHeader(DsmElement? element)
    {
        return element is null ? null : _headersByElement.GetValueOrDefault(element);
    }

    /// <summary>The row and column of an element, or null if it has none because it is expanded or hidden.</summary>
    public int? FindIndex(DsmElement? element)
    {
        return FindHeader(element) is { IsExpanded: false } header ? header.FirstRow : null;
    }

    private void AddHeader(DsmElement element, IReadOnlySet<DsmElement> expanded, IReadOnlySet<DsmElement>? included)
    {
        var children = element.Children.Where(child => included is null || included.Contains(child)).ToList();
        var isExpanded = children.Count > 0 && expanded.Contains(element);
        var firstRow = _rows.Count;

        // Reserve the place: containers come before their content, but the row count is only known afterwards.
        var position = _headers.Count;
        _headers.Add(null!);

        if (isExpanded)
        {
            foreach (var child in children)
            {
                AddHeader(child, expanded, included);
            }
        }

        var rowCount = isExpanded ? _rows.Count - firstRow : 1;
        var header = new DsmHeader(element, firstRow, rowCount, isExpanded, children.Count > 0);
        _headers[position] = header;
        _headersByElement[element] = header;

        if (!isExpanded)
        {
            _rows.Add(header);
        }
    }

    private void AddCells(DsmModel model)
    {
        for (var row = 0; row < Size; row++)
        {
            _cells.Add([]);
        }

        // Column by column, so every row ends up sorted.
        for (var column = 0; column < Size; column++)
        {
            var consumer = _rows[column].Element;
            foreach (var (provider, weight) in model.GetProviders(consumer))
            {
                if (FindIndex(provider) is { } row)
                {
                    _cells[row].Add(new DsmCell(column, weight, model.GetWeight(provider, consumer) > 0));
                }
            }
        }
    }
}
