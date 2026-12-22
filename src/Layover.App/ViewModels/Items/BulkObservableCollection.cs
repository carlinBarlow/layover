using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Layover.App.ViewModels.Items;

/// <summary>
/// An ObservableCollection that can swap its whole contents with a single Reset notification. Adding items one by
/// one would make a sorted, filtered view re-place every item individually; one Reset re-sorts once.
/// </summary>
public sealed class BulkObservableCollection<T> : ObservableCollection<T>
{
    public void ReplaceAll(IEnumerable<T> items)
    {
        CheckReentrancy();
        Items.Clear();
        foreach (var item in items) Items.Add(item);

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
