using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace CSharpCodeAnalyst.Features.Tree;

/// <summary>
///     ObservableCollection supporting bulk replace/insert/remove with a single Reset notification
///     so virtualized list controls do not process thousands of individual change events.
/// </summary>
public sealed class BulkObservableCollection<T> : ObservableCollection<T>
{
    public void ReplaceAll(IReadOnlyList<T> items)
    {
        CheckReentrancy();
        Items.Clear();
        for (var i = 0; i < items.Count; i++)
        {
            Items.Add(items[i]);
        }

        NotifyReset();
    }

    public void InsertRange(int index, IReadOnlyList<T> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        CheckReentrancy();

        if (Items is List<T> list)
        {
            list.InsertRange(index, items);
        }
        else
        {
            for (var i = 0; i < items.Count; i++)
            {
                Items.Insert(index + i, items[i]);
            }
        }

        NotifyReset();
    }

    public void RemoveRange(int index, int count)
    {
        if (count <= 0)
        {
            return;
        }

        CheckReentrancy();

        if (Items is List<T> list)
        {
            list.RemoveRange(index, count);
        }
        else
        {
            for (var i = 0; i < count; i++)
            {
                Items.RemoveAt(index);
            }
        }

        NotifyReset();
    }

    private void NotifyReset()
    {
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
