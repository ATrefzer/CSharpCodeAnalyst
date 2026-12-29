using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using CSharpCodeAnalyst.DsmMatrix.View;

namespace CSharpCodeAnalyst.Shared.Tabs;

/// <summary>
///     A tab created on demand for the dependency structure matrix, keyed by <see cref="Id" /> so that
///     rebuilding the matrix updates the existing tab in place instead of creating a duplicate. Owned by an
///     <see cref="System.Collections.ObjectModel.ObservableCollection{T}" /> on MainViewModel;
///     MainWindow's code-behind projects that collection onto the working-area TabControl.
/// </summary>
public sealed class DsmTabViewModel(string id, string title, DsmMatrixViewModel matrix) : ITabViewModel
{
    public DsmMatrixViewModel Matrix
    {
        get;
        set
        {
            if (ReferenceEquals(field, value))
            {
                return;
            }

            field = value;
            OnPropertyChanged();
        }
    } = matrix;

    public string Id { get; } = id;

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
    } = title;

    /// <summary>Set by the owner (MainViewModel) right after construction.</summary>
    public ICommand? CloseCommand { get; set; }

    /// <summary>
    ///     Opens a DSI file into this tab, replacing <see cref="Matrix" />. Set by the owner
    ///     (MainViewModel) right after construction, since the load needs the file dialog and the loading
    ///     indicator that live there. Bound from the DSM ribbon tab.
    /// </summary>
    public ICommand? OpenFileCommand { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
