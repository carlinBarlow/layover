using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Layover.Core;
using Layover.Core.Downloads;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.App.ViewModels;

/// <summary>A season in the Choose release dialog's list.</summary>
public sealed record ReleaseSeasonOption(int Number, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One release in the list: its name, what the name says about languages, size and seeders.</summary>
public sealed class ReleaseRowViewModel(ReleaseInfo release)
{
    public ReleaseInfo Release { get; } = release;
    public string Title => Release.Title;
    public IReadOnlyList<string> Hints => Release.Hints;
    public bool HasHints => Hints.Count > 0;

    /// <summary>"4.2 GB · 120 seeders · WEBDL-1080p · Nyaa · 3 days ago".</summary>
    public string Details => DisplayText.JoinParts(
        DisplayText.FileSize(Release.Size),
        Release.Seeders is { } s ? $"{s} seeder{(s == 1 ? "" : "s")}" : null,
        Release.Quality,
        Release.Indexer,
        Release.PublishedUtc is { } p ? DisplayText.Ago(p) : null);

    /// <summary>The language rules' score, when they gave one.</summary>
    public string? Score => Release.CustomFormatScore == 0 ? null : $"Score {Release.CustomFormatScore:+#;-#}";

    public bool IsRejected => Release.IsRejected;

    /// <summary>Why Radarr or Sonarr wouldn't pick it on its own. It can still be downloaded.</summary>
    public string? Rejection => Release.IsRejected ? "Not picked automatically: " + string.Join("; ", Release.Rejections) : null;

    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => Hints.Count > 0 ? $"{Title}, {string.Join(", ", Hints)}" : Title;
}

/// <summary>
/// Lists the releases Radarr or Sonarr can find for a movie or one season, best first, so one with the right
/// audio and subtitles can be picked by hand. The language tags are read from release names; a file's real
/// tracks are only known once it is downloaded (Layover checks then).
/// </summary>
public partial class ChooseReleaseViewModel : ObservableObject
{
    private readonly IDownloadService _downloads;
    private readonly ILogger _log;
    private readonly ArrApp _app;
    private readonly int _id;
    private readonly RequestOptions _options;
    private int _loadVersion;

    public ChooseReleaseViewModel(IDownloadService downloads, ILogger log, ArrApp app, int id, string title,
                                  IReadOnlyList<ReleaseSeasonOption>? seasons, RequestOptions options)
    {
        _downloads = downloads;
        _log = log;
        _app = app;
        _id = id;
        _options = options;
        Heading = $"Choose a release for {title}";
        Seasons = seasons ?? [];
        _selectedSeason = Seasons.FirstOrDefault(s => s.Number > 0) ?? Seasons.FirstOrDefault();
    }

    public string Heading { get; }
    public string Explanation =>
        $"These are the releases {ArrRules.Name(_app)} found. Language tags come from each release's name, so check " +
        "them before you pick; Layover tells you if a download arrives without the languages you chose in Settings.";

    public IReadOnlyList<ReleaseSeasonOption> Seasons { get; }
    public bool HasSeasons => Seasons.Count > 0;

    [ObservableProperty]
    private ReleaseSeasonOption? _selectedSeason;

    public ObservableCollection<ReleaseRowViewModel> Releases { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    private ReleaseRowViewModel? _selected;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool _isBusy;

    public bool IsIdle => !IsBusy;

    /// <summary>The picked release couldn't be sent; shown by the buttons.</summary>
    [ObservableProperty]
    private string? _error;

    /// <summary>"Searching…", "No releases found", errors. Shown over the list when it's empty.</summary>
    [ObservableProperty]
    private string? _status;

    /// <summary>The download was sent; the text is for a notice.</summary>
    public event EventHandler<string>? Grabbed;

    private int? Season => HasSeasons ? SelectedSeason?.Number : null;

    partial void OnSelectedSeasonChanged(ReleaseSeasonOption? value) => _ = LoadAsync();

    /// <summary>Asks Radarr or Sonarr to search its indexers. This takes a while: each indexer is asked live.</summary>
    public async Task LoadAsync()
    {
        if (HasSeasons && SelectedSeason is null) return;
        var version = ++_loadVersion;
        Releases.Clear();
        Selected = null;
        Error = null;
        IsBusy = true;
        Status = $"Asking {ArrRules.Name(_app)} to search… this can take up to a minute.";
        try
        {
            var found = await _downloads.FindReleasesAsync(_app, _id, Season, _options);
            if (version != _loadVersion) return;   // the season changed while searching
            foreach (var release in found.OrderBy(r => r.IsRejected).ThenByDescending(r => r.CustomFormatScore).ThenByDescending(r => r.Seeders ?? 0))
                Releases.Add(new ReleaseRowViewModel(release));
            Status = Releases.Count == 0 ? $"{ArrRules.Name(_app)} found no releases. Its indexers may not carry this title." : null;
        }
        catch (ArrException ex)
        {
            if (version != _loadVersion) return;
            _log.LogInformation("Finding releases failed: {Reason}", ex.Message);
            Status = ex.Message;
        }
        finally
        {
            if (version == _loadVersion) IsBusy = false;
        }
    }

    private bool CanDownload() => Selected is not null && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanDownload))]
    private async Task Download()
    {
        if (Selected is not { } row) return;
        IsBusy = true;
        Error = null;
        try
        {
            var outcome = await _downloads.GrabReleaseAsync(_app, _id, Season, row.Release);
            if (outcome.Ok) Grabbed?.Invoke(this, outcome.Message);
            else Error = outcome.Message;
        }
        catch (ArrException ex)
        {
            _log.LogInformation("Downloading a picked release failed: {Reason}", ex.Message);
            Error = ex.Message;
        }
        finally { IsBusy = false; }
    }
}
