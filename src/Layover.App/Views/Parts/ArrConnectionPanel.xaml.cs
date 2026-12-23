using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Layover.App.ViewModels;

namespace Layover.App.Views.Parts;

/// <summary>Address and key for Radarr or Sonarr in Settings. The key box can't be bound, so it is handed over here.</summary>
public partial class ArrConnectionPanel : UserControl
{
    public ArrConnectionPanel() => InitializeComponent();

    private async void Save_Click(object sender, RoutedEventArgs e) => await SaveAsync();

    private async void KeyBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await SaveAsync();
    }

    private void KeyBox_PasswordChanged(object sender, RoutedEventArgs e) =>
        KeyPlaceholder.Visibility = KeyBox.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private async Task SaveAsync()
    {
        if (DataContext is not ArrSettingsViewModel vm || vm.IsBusy) return;
        if (await vm.SaveAsync(KeyBox.Password)) KeyBox.Clear();
    }
}
