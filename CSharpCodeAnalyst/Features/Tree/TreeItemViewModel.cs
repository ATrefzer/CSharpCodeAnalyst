using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media.Imaging;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Shared.Messages;
using CSharpCodeAnalyst.Shared.Wpf;

namespace CSharpCodeAnalyst.Features.Tree;

[DebuggerDisplay("{Type} {Name}")]
public sealed class TreeItemViewModel : INotifyPropertyChanged, ICodeElementProvider
{
    public const double IndentPerLevel = 16.0;

    private readonly Action<TreeItemViewModel>? _onExpandedChanged;
    private IReadOnlyList<TreeItemViewModel> _children = [];
    private bool _hasVisibleChildren;
    private bool _isExpanded;
    private bool _isHighlighted;
    private bool _isVisible = true;

    public TreeItemViewModel(Action<TreeItemViewModel>? onExpandedChanged = null)
    {
        _onExpandedChanged = onExpandedChanged;
    }

    public string? Name { get; set; }
    public string? Type { get; set; }
    public TreeItemViewModel? Parent { get; init; }
    public int Depth { get; init; }
    public Thickness Indent => new(Depth * IndentPerLevel, 0, 0, 0);

    /// <summary>
    ///     Virtual nodes like external code have no code element assigned.
    /// </summary>
    public CodeElement? CodeElement { get; set; }

    /// <summary>
    ///     Copy-on-write snapshot of child nodes so background searches can traverse the tree
    ///     without racing against UI-thread refactoring edits.
    /// </summary>
    public IReadOnlyList<TreeItemViewModel> Children => Volatile.Read(ref _children);

    public BitmapImage? Icon
    {
        get
        {
            // Virtual root node for "External" uses namespace icon
            if (CodeElement == null && Type == "Virtual Root")
            {
                return CodeElementIconMapper.GetIcon(CodeElementType.Namespace);
            }

            return CodeElement != null ? CodeElementIconMapper.GetIcon(CodeElement.ElementType) : null;
        }
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value)
            {
                return;
            }

            _isExpanded = value;
            OnPropertyChanged(nameof(IsExpanded));
            _onExpandedChanged?.Invoke(this);
        }
    }

    public bool IsHighlighted
    {
        get => _isHighlighted;
        set
        {
            if (_isHighlighted == value)
            {
                return;
            }

            _isHighlighted = value;
            OnPropertyChanged(nameof(IsHighlighted));
        }
    }

    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (_isVisible == value)
            {
                return;
            }

            _isVisible = value;
            OnPropertyChanged(nameof(IsVisible));
        }
    }

    public bool HasVisibleChildren
    {
        get => _hasVisibleChildren;
        private set
        {
            if (_hasVisibleChildren == value)
            {
                return;
            }

            _hasVisibleChildren = value;
            OnPropertyChanged(nameof(HasVisibleChildren));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal void SetChildren(IReadOnlyList<TreeItemViewModel> children)
    {
        Volatile.Write(ref _children, children);
        HasVisibleChildren = ComputeHasVisibleChildren(children);
    }

    internal void AddChild(TreeItemViewModel child)
    {
        var current = _children;
        var updated = new List<TreeItemViewModel>(current.Count + 1);
        for (var i = 0; i < current.Count; i++)
        {
            updated.Add(current[i]);
        }

        updated.Add(child);
        Volatile.Write(ref _children, updated);
        if (child.IsVisible)
        {
            HasVisibleChildren = true;
        }
    }

    internal bool RemoveChild(TreeItemViewModel child)
    {
        var current = _children;
        var index = -1;
        for (var i = 0; i < current.Count; i++)
        {
            if (ReferenceEquals(current[i], child))
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            return false;
        }

        var updated = new List<TreeItemViewModel>(current.Count - 1);
        for (var i = 0; i < current.Count; i++)
        {
            if (i != index)
            {
                updated.Add(current[i]);
            }
        }

        Volatile.Write(ref _children, updated);
        HasVisibleChildren = ComputeHasVisibleChildren(updated);
        return true;
    }

    internal void ApplyState(bool isVisible, bool isHighlighted, bool isExpanded, bool hasVisibleChildren)
    {
        var visibleChanged = _isVisible != isVisible;
        var highlightedChanged = _isHighlighted != isHighlighted;
        var expandedChanged = _isExpanded != isExpanded;
        var hasChildrenChanged = _hasVisibleChildren != hasVisibleChildren;

        _isVisible = isVisible;
        _isHighlighted = isHighlighted;
        _isExpanded = isExpanded;
        _hasVisibleChildren = hasVisibleChildren;

        if (visibleChanged)
        {
            OnPropertyChanged(nameof(IsVisible));
        }

        if (highlightedChanged)
        {
            OnPropertyChanged(nameof(IsHighlighted));
        }

        if (expandedChanged)
        {
            OnPropertyChanged(nameof(IsExpanded));
        }

        if (hasChildrenChanged)
        {
            OnPropertyChanged(nameof(HasVisibleChildren));
        }
    }

    internal void SetExpandedSilent(bool value)
    {
        if (_isExpanded == value)
        {
            return;
        }

        _isExpanded = value;
        OnPropertyChanged(nameof(IsExpanded));
    }

    internal void SetVisibleSilent(bool value)
    {
        if (_isVisible == value)
        {
            return;
        }

        _isVisible = value;
        OnPropertyChanged(nameof(IsVisible));
    }

    internal void SetHasVisibleChildrenSilent(bool value)
    {
        HasVisibleChildren = value;
    }

    internal void RefreshHasVisibleChildren()
    {
        HasVisibleChildren = ComputeHasVisibleChildren(_children);
    }

    private static bool ComputeHasVisibleChildren(IReadOnlyList<TreeItemViewModel> children)
    {
        for (var i = 0; i < children.Count; i++)
        {
            if (children[i].IsVisible)
            {
                return true;
            }
        }

        return false;
    }

    private void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    internal bool CanShowContextMenuForItem()
    {
        return CodeElement?.ElementType is CodeElementType.Method or
            CodeElementType.Assembly or
            CodeElementType.Namespace or
            CodeElementType.Class or
            CodeElementType.Interface or
            CodeElementType.Struct or
            CodeElementType.Enum or
            CodeElementType.Field or
            CodeElementType.Property or
            CodeElementType.PropertyAccessor or
            CodeElementType.Event or
            CodeElementType.Delegate;
    }
}
