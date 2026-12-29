using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using CSharpCodeAnalyst.DsmMatrix.Layout;
using CSharpCodeAnalyst.DsmMatrix.Model;
using CSharpCodeAnalyst.DsmMatrix.Resources;

namespace CSharpCodeAnalyst.DsmMatrix.View;

/// <summary>How an element relates to the selected row.</summary>
[Flags]
public enum DsmRelation
{
    None = 0,

    /// <summary>The element uses the selected one.</summary>
    Consumer = 1,

    /// <summary>The element is used by the selected one.</summary>
    Provider = 2
}

/// <summary>
///     The state of a matrix on screen: what is expanded, filtered, selected and hovered, and the zoom. Has no
///     thread affinity, so it can be created on a worker thread.
/// </summary>
public sealed class DsmMatrixViewModel : INotifyPropertyChanged
{
    /// <summary>
    ///     The lower bound allows to shrink a large matrix to the window. Nothing is legible then, but layers and
    ///     cycle blocks still show.
    /// </summary>
    private const double MinZoom = 0.04;

    private const double MaxZoom = 4.0;
    private const double ZoomStep = 1.15;

    private readonly HashSet<DsmElement> _expanded = [];
    private readonly DsmModel _model;
    private readonly RelayCommand _showRelationMatrixCommand;

    /// <summary>The elements of the relation matrix, or null while the full matrix is shown.</summary>
    private HashSet<DsmElement>? _included;

    public DsmMatrixViewModel(DsmModel model)
    {
        _model = model;
        _expanded.Add(model.Root);
        Layout = DsmLayout.Create(model, _expanded);

        ShowFullMatrixCommand = new RelayCommand(ShowFullMatrix);
        _showRelationMatrixCommand = new RelayCommand(ShowRelationMatrix, () => SelectedRow is not null && SelectedColumn is not null);
    }

    public DsmLayout Layout { get; private set; }

    public double Zoom
    {
        get;
        private set => SetField(ref field, Math.Clamp(value, MinZoom, MaxZoom));
    } = 1.0;

    /// <summary>Whether the column headers show the element name or only its number.</summary>
    public bool ColumnNamesVisible
    {
        get;
        set => SetField(ref field, value);
    } = true;

    /// <summary>The selected provider. Can be an expanded element, which has a header but no row.</summary>
    public DsmElement? SelectedRow { get; private set; }

    /// <summary>The selected consumer.</summary>
    public DsmElement? SelectedColumn { get; private set; }

    public string SelectionText
    {
        get => SelectedRow is null && SelectedColumn is null
            ? string.Empty
            : $"{GetDisplayName(SelectedColumn)} - {GetDisplayName(SelectedRow)}";
    }

    public int? HoveredRow { get; private set; }

    public int? HoveredColumn { get; private set; }

    /// <summary>Leaves the relation matrix and resets the zoom.</summary>
    public ICommand ShowFullMatrixCommand { get; }

    /// <summary>Reduces the matrix to the two elements of the selected cell and everything inside them.</summary>
    public ICommand ShowRelationMatrixCommand
    {
        get => _showRelationMatrixCommand;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public static string GetDisplayName(DsmElement? element)
    {
        return element switch
        {
            null => string.Empty,
            { IsRoot: true } => Strings.Root,
            _ => element.Name
        };
    }

    public void Select(DsmElement? row, DsmElement? column)
    {
        if (SelectedRow == row && SelectedColumn == column)
        {
            return;
        }

        SelectedRow = row;
        SelectedColumn = column;
        OnPropertyChanged(nameof(SelectedRow));
        OnPropertyChanged(nameof(SelectedColumn));
        OnPropertyChanged(nameof(SelectionText));
        _showRelationMatrixCommand.RaiseCanExecuteChanged();
    }

    public void Hover(int? row, int? column)
    {
        if (HoveredRow == row && HoveredColumn == column)
        {
            return;
        }

        HoveredRow = row;
        HoveredColumn = column;
        OnPropertyChanged(nameof(HoveredRow));
        OnPropertyChanged(nameof(HoveredColumn));
    }

    /// <param name="recursive">Applies the new state to everything below the element as well.</param>
    public void ToggleExpanded(DsmElement element, bool recursive)
    {
        if (Layout.FindHeader(element) is not { IsExpandable: true } header)
        {
            return;
        }

        SetExpanded(element, !header.IsExpanded, recursive);
        UpdateLayout();
    }

    /// <param name="direction">Positive zooms in, negative zooms out.</param>
    public void ZoomBy(int direction)
    {
        Zoom *= Math.Pow(ZoomStep, Math.Sign(direction));
    }

    /// <summary>How <paramref name="element" /> relates to the selected row.</summary>
    public DsmRelation GetRelationToSelectedRow(DsmElement element)
    {
        if (SelectedRow is null)
        {
            return DsmRelation.None;
        }

        var relation = DsmRelation.None;
        if (_model.GetWeight(element, SelectedRow) > 0)
        {
            relation |= DsmRelation.Consumer;
        }

        if (_model.GetWeight(SelectedRow, element) > 0)
        {
            relation |= DsmRelation.Provider;
        }

        return relation;
    }

    public int GetWeight(DsmElement consumer, DsmElement provider)
    {
        return _model.GetWeight(consumer, provider);
    }

    private void SetExpanded(DsmElement element, bool isExpanded, bool recursive)
    {
        if (isExpanded)
        {
            _expanded.Add(element);
        }
        else
        {
            _expanded.Remove(element);
        }

        if (!recursive)
        {
            return;
        }

        foreach (var child in element.Children)
        {
            if (_included is null || _included.Contains(child))
            {
                SetExpanded(child, isExpanded, true);
            }
        }
    }

    private void ShowFullMatrix()
    {
        _included = null;
        UpdateLayout();
        Zoom = 1.0;
    }

    private void ShowRelationMatrix()
    {
        if (SelectedRow is null || SelectedColumn is null)
        {
            return;
        }

        _included = [];
        Include(SelectedRow);
        Include(SelectedColumn);
        UpdateLayout();

        // The relation matrix is small. Opened from a zoomed out overview it would be tiny.
        Zoom = 1.0;
    }

    /// <summary>Includes an element with its whole content and the path that leads to it.</summary>
    private void Include(DsmElement element)
    {
        for (var ancestor = element.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            _included!.Add(ancestor);
        }

        var open = new Stack<DsmElement>([element]);
        while (open.TryPop(out var current))
        {
            _included!.Add(current);
            foreach (var child in current.Children)
            {
                open.Push(child);
            }
        }
    }

    private void UpdateLayout()
    {
        Hover(null, null);
        Layout = DsmLayout.Create(_model, _expanded, _included);
        OnPropertyChanged(nameof(Layout));

        Select(Layout.FindHeader(SelectedRow)?.Element, Layout.FindHeader(SelectedColumn)?.Element);
    }

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            OnPropertyChanged(propertyName);
        }
    }

    private void OnPropertyChanged(string? propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    /// <summary>
    ///     Does not use CommandManager.RequerySuggested, which belongs to the thread that subscribes. The view
    ///     model may be created on a worker thread.
    /// </summary>
    private sealed class RelayCommand(Action execute, Func<bool>? canExecute = null) : ICommand
    {
        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter)
        {
            return canExecute is null || canExecute();
        }

        public void Execute(object? parameter)
        {
            execute();
        }

        public void RaiseCanExecuteChanged()
        {
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
