using System.Windows;
using Layover.App.ViewModels;
using Layover.App.Views.Dialogs;
using Layover.Core;
using Layover.Core.Downloads;
using Layover.Core.Models;
using Layover.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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

    /// <summary>Opens Fix match for a movie or show. True when a new match was applied.</summary>
    bool ShowFixMatch(LibraryKind kind, int itemId, string title, int? year);

    /// <summary>Asks for a show's Skip Intro times. Null when cancelled; both times null when cleared.</summary>
    IntroTimes? ShowIntroTimes(string showTitle, long? startMs, long? endMs);

    /// <summary>Picks collections for a movie or show. Null when cancelled.</summary>
    CollectionsResult? ShowCollections(string title, IReadOnlyList<CollectionChoice> choices);

    /// <summary>Asks for one line of text. Null when cancelled; never empty otherwise.</summary>
    string? PromptText(string title, string heading, string initial, string okText);

    /// <summary>Shows the Rename helper's suggestions. The ticked ones, or null when cancelled.</summary>
    IReadOnlyList<RenameSuggestion>? ReviewRenames(IReadOnlyList<RenameSuggestion> suggestions);

    /// <summary>
    /// Lists the releases Radarr or Sonarr finds for a movie, or a season of a show, to pick one by hand.
    /// What Radarr or Sonarr said when one was sent, or null when cancelled.
    /// </summary>
    /// <param name="id">TMDB id for a movie, TheTVDB id for a show.</param>
    /// <param name="seasons">The show's seasons to search; null for a movie.</param>
    string? ChooseRelease(ArrApp app, int id, string title, IReadOnlyList<ReleaseSeasonOption>? seasons, RequestOptions options);
}

public sealed class DialogService(IServiceProvider services) : IDialogService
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

    public bool ShowFixMatch(LibraryKind kind, int itemId, string title, int? year)
    {
        var vm = services.GetRequiredService<FixMatchViewModel>();
        vm.Init(kind, itemId, title, year);
        var dialog = new FixMatchDialog(vm) { Owner = Owner };
        return dialog.ShowDialog() == true;
    }

    public IntroTimes? ShowIntroTimes(string showTitle, long? startMs, long? endMs)
    {
        var dialog = new IntroDialog(showTitle, startMs, endMs) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }

    public CollectionsResult? ShowCollections(string title, IReadOnlyList<CollectionChoice> choices)
    {
        var dialog = new CollectionsDialog(title, choices) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }

    public string? PromptText(string title, string heading, string initial, string okText)
    {
        var dialog = new TextPromptDialog(title, heading, initial, okText) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }

    public IReadOnlyList<RenameSuggestion>? ReviewRenames(IReadOnlyList<RenameSuggestion> suggestions)
    {
        var dialog = new RenameDialog(suggestions) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }

    public string? ChooseRelease(ArrApp app, int id, string title, IReadOnlyList<ReleaseSeasonOption>? seasons, RequestOptions options)
    {
        var vm = new ChooseReleaseViewModel(services.GetRequiredService<IDownloadService>(),
            services.GetRequiredService<ILogger<ChooseReleaseViewModel>>(), app, id, title, seasons, options);
        var dialog = new ChooseReleaseDialog(vm) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }
}
