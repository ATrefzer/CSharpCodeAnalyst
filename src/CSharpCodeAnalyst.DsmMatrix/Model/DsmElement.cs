namespace CSharpCodeAnalyst.DsmMatrix.Model;

/// <summary>
///     One element of the matrix hierarchy: an assembly, a namespace or a type. Holds no view state;
///     what is expanded or filtered lives in the view model.
/// </summary>
public sealed class DsmElement
{
    private readonly List<DsmElement> _children = [];

    internal DsmElement(string name, string typeName, DsmElement? parent, string? codeElementId, bool isGenerated)
    {
        Name = name;
        TypeName = typeName;
        Parent = parent;
        CodeElementId = codeElementId;
        IsGenerated = isGenerated;
        Level = parent is null ? 0 : parent.Level + 1;
        parent?._children.Add(this);
    }

    /// <summary>Name relative to the parent. May contain dots when namespaces were merged.</summary>
    public string Name { get; }

    public string TypeName { get; internal set; }

    /// <summary>Id in the code graph, or null when the matrix was not built from one.</summary>
    public string? CodeElementId { get; }

    /// <summary>Written by a tool and not by a person. Always false when the source does not know it.</summary>
    public bool IsGenerated { get; }

    public DsmElement? Parent { get; }

    public IReadOnlyList<DsmElement> Children
    {
        get => _children;
    }

    /// <summary>Distance to the root, which has level 0.</summary>
    public int Level { get; }

    /// <summary>The lookup number shown in both headers: the position in the fully expanded tree.</summary>
    public int Order { get; internal set; }

    public bool IsRoot
    {
        get => Parent is null;
    }

    public string FullName
    {
        get => Parent is null || Parent.IsRoot ? Name : $"{Parent.FullName}.{Name}";
    }

    /// <summary>Puts the children into the given order, a permutation of the current indices.</summary>
    internal void ReorderChildren(IReadOnlyList<int> order)
    {
        var reordered = order.Select(index => _children[index]).ToList();
        _children.Clear();
        _children.AddRange(reordered);
    }

    public override string ToString()
    {
        return FullName;
    }
}
