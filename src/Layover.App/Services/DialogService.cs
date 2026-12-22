using System.Windows;
using Microsoft.Win32;

namespace Layover.App.Services;

/// <summary>Native dialogs, kept out of view models so they stay free of WPF window code.</summary>
public interface IDialogService
{
    /// <summary>Shows a folder picker. Returns the chosen folder, or null if cancelled.</summary>
    string? PickFolder(string title);

    /// <summary>Asks a yes/no question. True when the user confirms.</summary>
    bool Confirm(string title, string message);

    void ShowError(string title, string message);
}

public sealed class DialogService : IDialogService
{
    private static Window? Owner => Application.Current?.MainWindow;

    public string? PickFolder(string title)
    {
        var dialog = new OpenFolderDialog { Title = title, Multiselect = false };
        return dialog.ShowDialog(Owner) == true ? dialog.FolderName : null;
    }

    public bool Confirm(string title, string message) =>
        Owner is { } owner
            ? MessageBox.Show(owner, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes
            : MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    public void ShowError(string title, string message)
    {
        if (Owner is { } owner) MessageBox.Show(owner, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        else MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
