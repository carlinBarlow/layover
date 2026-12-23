using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Layover.App.Interop;
using Layover.Core;

namespace Layover.App.Views.Dialogs;

/// <summary>
/// The Rename helper's review: each file's current name and the suggested one, ticked by default. Nothing on
/// disk changes here; the ticked renames come back as the result for the caller to apply.
/// </summary>
public partial class RenameDialog : Window
{
    private readonly List<Row> _rows;

    public RenameDialog(IReadOnlyList<RenameSuggestion> suggestions)
    {
        InitializeComponent();
        _rows = suggestions.Select(s => new Row(s) { IsChecked = !s.IsBlocked }).ToList();
        foreach (var row in _rows) row.PropertyChanged += Row_PropertyChanged;
        RenameList.ItemsSource = _rows;
        HeadingText.Text = suggestions.Count == 1 ? "1 file could have a tidier name" : $"{suggestions.Count} files could have tidier names";
        UpdateButton();
    }

    public IReadOnlyList<RenameSuggestion>? Result { get; private set; }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBar.Apply(this, (Color)FindResource("SurfaceColor"));
    }

    private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e) => UpdateButton();

    private void AllBox_Click(object sender, RoutedEventArgs e)
    {
        var all = AllBox.IsChecked == true;
        foreach (var row in _rows.Where(r => !r.Rename.IsBlocked)) row.IsChecked = all;
    }

    private void UpdateButton()
    {
        var count = _rows.Count(r => r.IsChecked);
        RenameButton.Content = count == 1 ? "Rename 1 file" : $"Rename {count} files";
        RenameButton.IsEnabled = count > 0;
        AllBox.IsChecked = count == _rows.Count(r => !r.Rename.IsBlocked);
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        Result = _rows.Where(r => r.IsChecked).Select(r => r.Rename).ToList();
        DialogResult = true;
    }

    private sealed partial class Row(RenameSuggestion rename) : ObservableObject
    {
        public RenameSuggestion Rename { get; } = rename;

        [ObservableProperty]
        private bool _isChecked;
    }
}
