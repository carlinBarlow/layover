using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Layover.App.Interop;
using Layover.Core.Services;

namespace Layover.App.Views.Dialogs;

/// <summary>Which collections to keep a movie or show in, and names for new ones to create (ticked).</summary>
public sealed record CollectionsResult(IReadOnlyList<int> CollectionIds, IReadOnlyList<string> NewNames);

/// <summary>Ticks for every collection, plus a box to start a new one. Nothing is saved until Save.</summary>
public partial class CollectionsDialog : Window
{
    private readonly ObservableCollection<Row> _rows;

    public CollectionsDialog(string title, IReadOnlyList<CollectionChoice> choices)
    {
        InitializeComponent();
        HeadingText.Text = $"Collections for {title}";
        _rows = new(choices.Select(c => new Row(c.Id, c.Name) { IsChecked = c.Contains }));
        ChoiceList.ItemsSource = _rows;
        UpdateNoneText();
        Loaded += (_, _) => (choices.Count == 0 ? NewNameBox : (IInputElement)this).Focus();
    }

    public CollectionsResult? Result { get; private set; }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBar.Apply(this, (Color)FindResource("SurfaceColor"));
    }

    private void Add_Click(object sender, RoutedEventArgs e) => AddNew();

    private void NewNameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        AddNew();
    }

    /// <summary>Lists the typed name as a ticked row; an existing name just gets ticked.</summary>
    private void AddNew()
    {
        var name = NewNameBox.Text.Trim();
        if (name.Length == 0) return;
        var existing = _rows.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.CurrentCultureIgnoreCase));
        if (existing is not null) existing.IsChecked = true;
        else _rows.Add(new Row(null, name) { IsChecked = true });
        NewNameBox.Clear();
        UpdateNoneText();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        AddNew();   // a name typed but not yet added counts
        Result = new CollectionsResult(
            _rows.Where(r => r.IsChecked && r.Id is not null).Select(r => r.Id!.Value).ToList(),
            _rows.Where(r => r.IsChecked && r.Id is null).Select(r => r.Name).ToList());
        DialogResult = true;
    }

    private void UpdateNoneText() => NoneText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    private sealed partial class Row(int? id, string name) : ObservableObject
    {
        public int? Id { get; } = id;
        public string Name { get; } = name;

        [ObservableProperty]
        private bool _isChecked;
    }
}
