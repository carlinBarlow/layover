using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Layover.App.ViewModels;

namespace Layover.App.Views;

public partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    // A PasswordBox's text can't be bound (by design, so it never sits in a view model property), so it's
    // handed over here; the box empties once the key is saved
    private async void SaveApiKey_Click(object sender, RoutedEventArgs e) => await SaveApiKeyAsync();

    private async void ApiKeyBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await SaveApiKeyAsync();
    }

    private async Task SaveApiKeyAsync()
    {
        if (DataContext is not SettingsViewModel vm || !vm.CanSaveKey) return;
        if (await vm.SaveApiKeyAsync(ApiKeyBox.Password)) ApiKeyBox.Clear();
    }
}
