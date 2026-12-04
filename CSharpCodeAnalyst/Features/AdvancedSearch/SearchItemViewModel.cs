using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Media.Imaging;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Shared.Messages;
using CSharpCodeAnalyst.Shared.Wpf;

namespace CSharpCodeAnalyst.Features.AdvancedSearch;

[DebuggerDisplay("{Type} {Name} - {FullPath}")]
public sealed class SearchItemViewModel : INotifyPropertyChanged, ICodeElementProvider
{
    private readonly Action<SearchItemViewModel, bool>? _onSelectionChanged;
    private string _details = string.Empty;
    private bool _isSelected;
    private double _sortValue;

    public SearchItemViewModel(Action<SearchItemViewModel, bool>? onSelectionChanged = null)
    {
        _onSelectionChanged = onSelectionChanged;
    }

    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public CodeElement? CodeElement { get; set; }

    public string Details
    {
        get => _details;
        set
        {
            if (_details == value)
            {
                return;
            }

            _details = value;
            OnPropertyChanged(nameof(Details));
        }
    }

    public double SortValue
    {
        get => _sortValue;
        set => _sortValue = value;
    }

    internal void SetQueryInfo(string details, double sortValue)
    {
        _sortValue = sortValue;
        Details = details;
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            OnPropertyChanged(nameof(IsSelected));
            _onSelectionChanged?.Invoke(this, value);
        }
    }

    internal void SetSelectedSilent(bool value)
    {
        if (_isSelected == value)
        {
            return;
        }

        _isSelected = value;
        OnPropertyChanged(nameof(IsSelected));
    }

    public BitmapImage? Icon
    {
        get => CodeElement != null ? CodeElementIconMapper.GetIcon(CodeElement.ElementType) : null;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}