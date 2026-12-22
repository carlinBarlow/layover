using System.Diagnostics;
using System.IO;   // WPF projects leave System.IO out of implicit usings
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.App.Navigation;
using Layover.App.Services;
using Layover.Core.Models;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.App.ViewModels;

/// <summary>What the movie and show pages share: loading by id, Fix match, Refresh metadata, Show in folder.</summary>
public abstract partial class DetailPageViewModel : ObservableObject, INavigationAware
{
    protected DetailPageViewModel(IMetadataService metadata, IDialogService dialogs, ILogger log)
    {
        Metadata = metadata;
        Dialogs = dialogs;
        Log = log;

        // After a scan, a metadata change or playback (new progress, Resume point, watched tick)
        WeakReferenceMessenger.Default.Register<DetailPageViewModel, LibraryChangedMessage>(this, static (vm, msg) =>
        {
            if (vm.ItemId != 0) _ = vm.ReloadAsync();
        });
    }

    protected IMetadataService Metadata { get; }
    protected IDialogService Dialogs { get; }
    protected ILogger Log { get; }

    protected int ItemId { get; private set; }
    protected abstract LibraryKind Kind { get; }

    /// <summary>The current title and year, used to prefill Fix match.</summary>
    protected abstract (string Title, int? Year) SearchHint { get; }

    /// <summary>The file or folder that "Show in folder" reveals.</summary>
    protected abstract string? LocationPath { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FixMatchCommand), nameof(RefreshMetadataCommand))]
    private bool _isBusy;

    /// <summary>True when the item no longer exists (its library was removed while this page was in the back history).</summary>
    [ObservableProperty]
    private bool _isGone;

    public async Task OnNavigatedToAsync(object? parameter)
    {
        if (ItemIdFrom(parameter) is { } id) ItemId = id;
        await ReloadAsync();
    }

    /// <summary>The item id from the navigation parameter: a plain id here; the show page also takes a season.</summary>
    protected virtual int? ItemIdFrom(object? parameter) => parameter as int?;

    protected abstract Task ReloadAsync();

    /// <summary>"Details not found on TMDB" and similar, shown under the title; null when matched.</summary>
    protected static string? StatusNoteFor(MetadataStatus status) => status switch
    {
        MetadataStatus.Pending => "Details will be fetched the next time you're online.",
        MetadataStatus.NotFound => "No match found on TMDB. Use Fix match in the ⋯ menu to pick the right one.",
        _ => null,
    };

    private bool CanChangeMetadata() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanChangeMetadata))]
    private void FixMatch()
    {
        var (title, year) = SearchHint;
        if (Dialogs.ShowFixMatch(Kind, ItemId, title, year)) NotifyLibraryChanged();
    }

    [RelayCommand(CanExecute = nameof(CanChangeMetadata))]
    private async Task RefreshMetadata()
    {
        IsBusy = true;
        try
        {
            if (!await Metadata.RefreshAsync(Kind, ItemId))
                Dialogs.ShowError("No match found",
                    $"TMDB still has no match for \"{SearchHint.Title}\". Use Fix match to search for it by hand.");
        }
        catch (InvalidOperationException ex)
        {
            Dialogs.ShowError("Couldn't refresh details", ex.Message);
        }
        catch (Exception ex)
        {
            Log.LogWarning(ex, "Refreshing metadata failed");
            Dialogs.ShowError("Couldn't refresh details", "Something went wrong while talking to TMDB. Try again later.");
        }
        finally
        {
            IsBusy = false;
        }
        NotifyLibraryChanged();
    }

    [RelayCommand]
    private void ShowInFolder()
    {
        var path = LocationPath;
        if (path is null || !(File.Exists(path) || Directory.Exists(path)))
        {
            Dialogs.ShowError("Can't find the file", "The file isn't there right now. If it's on an external drive, plug it in and try again.");
            return;
        }
        // /select opens the folder with the file highlighted; a folder path just opens the folder
        var args = File.Exists(path) ? $"/select,\"{path}\"" : $"\"{path}\"";
        Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
    }

    // This page reloads through its own LibraryChangedMessage handler, along with the grids and Home
    protected static void NotifyLibraryChanged() => WeakReferenceMessenger.Default.Send(new LibraryChangedMessage());
}
