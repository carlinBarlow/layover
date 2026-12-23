using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;   // WPF projects leave System.IO out of implicit usings
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Layover.App.Interop;
using Layover.App.Playback;
using Layover.Core;
using Layover.Core.Models;
using Layover.Core.Parsing;
using Layover.Core.Services;
using Layover.Infrastructure.Playback;
using LibVLCSharp.Shared;
using Microsoft.Extensions.Logging;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace Layover.App.ViewModels;

/// <summary>An entry in the subtitle or audio menu. Id -1 is "Off".</summary>
public sealed record TrackOption(int Id, string Name, bool IsCurrent);

/// <summary>
/// One playback session: owns the LibVLC MediaPlayer, saves progress, and exposes time, volume and tracks to
/// the player window. Window concerns (full screen, auto hiding controls, keyboard) stay in PlayerWindow.
/// </summary>
public sealed partial class PlayerViewModel : ObservableObject, IDisposable
{
    private readonly LibVLC _libVlc;
    private readonly IPlaybackStateService _state;
    private readonly ISettingsService _settings;
    private readonly ILibraryReader _reader;
    private readonly IPlaybackPreparer _preparer;
    private readonly TrickplayStore _previews;
    private readonly ILogger<PlayerViewModel> _log;
    private readonly Dispatcher _ui = Application.Current.Dispatcher;
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    private readonly DispatcherTimer _subtitleTimeout = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _upNextTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>How long the "Up next" card counts down before the next episode starts.</summary>
    public const int UpNextSeconds = 10;

    // Per item: everything here is reset by Load, since one window can play several episodes in a row
    private PlayableInfo? _item;
    private long _startMs;
    private PlaybackState _saved = new();
    private IReadOnlyList<SubtitleFileInfo> _subtitleFiles = [];
    private bool _userChoseAudio, _userChoseSubtitle;
    private bool _hasPlayed, _ended;
    private IntroRange? _intro;
    private DateTime _startedUtc;

    private bool _stopped, _switching, _tracksRefreshQueued;

    // Subtitle files are added one at a time after playback starts, so each new track id is known to belong to
    // its file. (Added up front, VLC reorders them and takes the language from the last word of the file name,
    // so "Movie.en.forced.srt" would be language "forced".)
    private readonly Queue<PendingSubtitle> _subtitleQueue = new();
    private PendingSubtitle? _pendingSubtitle;
    private readonly Dictionary<int, SubtitleFileInfo> _externalTracks = [];

    private sealed record PendingSubtitle(SubtitleFileInfo File, bool SelectWhenLoaded);

    public PlayerViewModel(Lazy<LibVLC> libVlc, IPlaybackStateService state, ISettingsService settings, ILibraryReader reader,
                           IPlaybackPreparer preparer, TrickplayStore previews, ILogger<PlayerViewModel> log)
    {
        _previews = previews;
        _libVlc = libVlc.Value;
        _state = state;
        _settings = settings;
        _reader = reader;
        _preparer = preparer;
        _log = log;
        _volume = Math.Clamp(settings.Current.Volume, 0, 100);

        MediaPlayer = new MediaPlayer(_libVlc)
        {
            EnableHardwareDecoding = settings.Current.HardwareDecoding,
            // The overlay handles mouse and keyboard; VLC's own handlers would fight it
            EnableMouseInput = false,
            EnableKeyInput = false,
        };

        // LibVLC raises events on its own threads. Never call back into the player from inside a handler
        // (it can deadlock), and never touch bound properties off the UI thread. So: hop to the UI thread first.
        MediaPlayer.TimeChanged += (_, e) => Ui(() => TimeMs = e.Time);
        MediaPlayer.LengthChanged += (_, e) => Ui(() => LengthMs = e.Length);
        MediaPlayer.Playing += (_, _) => Ui(OnPlaying);
        MediaPlayer.Paused += (_, _) => Ui(OnPaused);
        MediaPlayer.EndReached += (_, _) => Ui(() => _ = OnEndReachedAsync());
        MediaPlayer.EncounteredError += (_, _) => Ui(OnError);
        MediaPlayer.ESAdded += (_, e) =>
        {
            var (type, id) = (e.Type, e.Id);
            Ui(() => { OnTrackAdded(type, id); QueueTrackRefresh(); });
        };
        MediaPlayer.ESDeleted += (_, _) => Ui(QueueTrackRefresh);
        MediaPlayer.ESSelected += (_, _) => Ui(QueueTrackRefresh);

        _saveTimer.Tick += async (_, _) => await SaveProgressAsync();
        _subtitleTimeout.Tick += (_, _) => OnSubtitleLoadTimedOut();
        _upNextTimer.Tick += (_, _) => OnUpNextTick();
    }

    public MediaPlayer MediaPlayer { get; }

    /// <summary>Asks the window to show a short message ("Subtitles: English", "Volume 60%").</summary>
    public event Action<string>? ToastRequested;

    /// <summary>Asks the window to close (the file finished).</summary>
    public event Action? CloseRequested;

    // ------------------------------------------------------------------ state shown in the window

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private string _title = "";

    /// <summary>"S01E02 · Pilot" for an episode.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private string? _subtitle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimeText), nameof(EndsAtText))]
    private long _timeMs;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LengthText), nameof(EndsAtText))]
    private long _lengthMs;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayPauseGlyph))]
    private bool _isPlaying;

    /// <summary>Paused by the user (not merely loading), for the big play symbol in the middle.</summary>
    [ObservableProperty]
    private bool _isPaused;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VolumeGlyph))]
    private double _volume;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VolumeGlyph))]
    private bool _isMuted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubtitleDelayText))]
    private long _subtitleDelayMs;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullscreenGlyph))]
    private bool _isFullscreen;

    /// <summary>The small always on top window; the window sets it.</summary>
    [ObservableProperty]
    private bool _isMini;

    [ObservableProperty]
    private string? _errorMessage;

    /// <summary>The episode after this one, looked up when an episode starts; null for movies and last episodes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNextEpisode), nameof(NextEpisodeTooltip))]
    private UpNextInfo? _nextEpisode;

    /// <summary>The "Up next" card shown when an episode ends.</summary>
    [ObservableProperty]
    private bool _isUpNextVisible;

    /// <summary>False once the countdown is cancelled (Esc): the card stays, waiting for Play now or Close.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpNextCountdownText))]
    private bool _isUpNextCounting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpNextCountdownText))]
    private int _upNextSecondsLeft;

    /// <summary>Within the intro: show the Skip Intro button.</summary>
    [ObservableProperty]
    private bool _showSkipIntro;

    /// <summary>The file's chapters, once playback has started; empty when it has fewer than two.</summary>
    [ObservableProperty]
    private IReadOnlyList<ChapterMark> _chapterList = [];

    /// <summary>The seek bar previews for this file, when they've been made (and the file hasn't changed since).</summary>
    public TrickplayManifest? Previews { get; private set; }
    private readonly Dictionary<int, BitmapSource?> _previewSheets = [];

    public bool HasNextEpisode => NextEpisode is not null;
    public string? NextEpisodeTooltip => NextEpisode is { } n ? $"Next episode: {n.Heading} (N)" : null;
    public string UpNextCountdownText => IsUpNextCounting ? $"Starts in {UpNextSecondsLeft} s" : "";

    public ObservableCollection<TrackOption> AudioTracks { get; } = [];
    public ObservableCollection<TrackOption> SubtitleTracks { get; } = [];
    public bool HasNoAudioTracks => AudioTracks.Count == 0;

    public string WindowTitle => Subtitle is null ? Title : $"{Title} · {Subtitle}";
    public string TimeText => DisplayText.Clock(TimeMs);
    public string LengthText => DisplayText.Clock(LengthMs);

    /// <summary>"Ends at 9:41 PM": handy for judging whether a film fits before landing.</summary>
    public string? EndsAtText => LengthMs > 0
        ? "Ends at " + DateTime.Now.AddMilliseconds(Math.Max(0, LengthMs - TimeMs)).ToString("t", CultureInfo.CurrentCulture)
        : null;

    public string SubtitleDelayText => FormatDelay(SubtitleDelayMs);

    /// <summary>The folder of the playing file, where "Load from file" starts.</summary>
    public string? MediaFolder => _item is null ? null : Path.GetDirectoryName(_item.FilePath);

    public string PlayPauseGlyph => IsPlaying ? "\uE769" : "\uE768";
    public string VolumeGlyph => IsMuted || Volume <= 0 ? "\uE74F" : "\uE767";
    public string FullscreenGlyph => IsFullscreen ? "\uE73F" : "\uE740";

    // ------------------------------------------------------------------ lifetime

    /// <summary>
    /// Sets up for one item; call <see cref="Start"/> next. Called again by the same session for the next episode,
    /// so everything about the previous item is cleared here.
    /// </summary>
    public void Load(PlaybackRequest request)
    {
        _item = request.Item;
        _startMs = request.StartMs;
        _saved = request.State;
        _subtitleFiles = request.Subtitles;

        _userChoseAudio = _userChoseSubtitle = false;
        _hasPlayed = _ended = false;
        _intro = null;
        _subtitleQueue.Clear();
        _pendingSubtitle = null;
        _subtitleTimeout.Stop();
        _externalTracks.Clear();
        AudioTracks.Clear();
        SubtitleTracks.Clear();
        OnPropertyChanged(nameof(HasNoAudioTracks));

        StopUpNext();
        NextEpisode = null;
        ChapterList = [];
        LoadPreviews(request.Item);
        ShowSkipIntro = false;
        ErrorMessage = null;
        IsPaused = false;
        TimeMs = 0;
        LengthMs = 0;
        Title = request.Item.Title;
        Subtitle = request.Item.Subtitle;
        SubtitleDelayMs = request.State.SubtitleDelayMs;   // applied again once playback starts, in case this didn't stick
    }

    /// <summary>Starts playback. Call once the VideoView has its MediaPlayer.</summary>
    public void Start()
    {
        if (_item is null) return;
        using var media = new Media(_libVlc, _item.FilePath, FromType.FromPath);
        if (_startMs > 0)
            media.AddOption(":start-time=" + (_startMs / 1000.0).ToString("0.###", CultureInfo.InvariantCulture));

        // LibVLC was created with --no-sub-autodetect-file, so the only external subtitles are the ones we
        // add (matched by the same rules the library scan uses), once playback has started
        _startedUtc = DateTime.UtcNow;
        MediaPlayer.Play(media);   // the player keeps its own reference to the media
        _saveTimer.Start();
        _log.LogInformation("Playing {Kind} {Id} from {Start}", _item.Kind, _item.Id, DisplayText.Clock(_startMs));

        if (_item is { Kind: MediaKind.Episode, IsExtra: false }) _ = LookUpNextEpisodeAsync(_item.Id);
    }

    private async Task LookUpNextEpisodeAsync(int episodeId)
    {
        try
        {
            var next = await _reader.GetEpisodeAfterAsync(episodeId);
            if (_item?.Id == episodeId && _item.Kind == MediaKind.Episode) NextEpisode = next;   // still the same episode
        }
        catch (Exception ex) { _log.LogWarning(ex, "Looking up the episode after {Id} failed", episodeId); }
    }

    /// <summary>Saves progress and track choices, then stops. Safe to call more than once.</summary>
    public async Task StopAndSaveAsync()
    {
        if (_stopped) return;
        _stopped = true;
        _saveTimer.Stop();
        StopUpNext();
        SleepBlocker.AllowSleep();

        await SaveItemAsync();

        _settings.Current.Volume = Volume;
        try { await _settings.SaveAsync(); }
        catch (Exception ex) { _log.LogWarning(ex, "Saving the volume failed"); }

        // Stop() waits for VLC's threads, and the video thread may need the UI thread meanwhile: never block it
        await Task.Run(MediaPlayer.Stop);
    }

    /// <summary>The current item's progress and the tracks the user picked.</summary>
    private async Task SaveItemAsync()
    {
        await SaveProgressAsync();
        if (_item is null or { IsExtra: true } || !_hasPlayed || _ended) return;

        // Only what the user picked is remembered. Tracks chosen from the preferences aren't saved, so
        // changing a preference in Settings still applies to things already started.
        var audio = _userChoseAudio ? MediaPlayer.AudioTrack : _saved.AudioTrackId;
        int? spu = _saved.SubtitleTrackId;
        var spuPath = _saved.ExternalSubtitlePath;
        if (_userChoseSubtitle)
        {
            spu = MediaPlayer.Spu;
            spuPath = _externalTracks.GetValueOrDefault(MediaPlayer.Spu)?.Path;   // a file's id can differ next time
        }
        try { await _state.SaveTrackPrefsAsync(_item.Kind, _item.Id, audio, spu, spuPath, SubtitleDelayMs); }
        catch (Exception ex) { _log.LogWarning(ex, "Saving track choices failed"); }
    }

    public void Dispose()
    {
        _saveTimer.Stop();
        _subtitleTimeout.Stop();
        _upNextTimer.Stop();
        MediaPlayer.Dispose();
    }

    private void Ui(Action action) => _ui.BeginInvoke(action);

    // ------------------------------------------------------------------ player events (on the UI thread)

    private void OnPlaying()
    {
        IsPlaying = true;
        IsPaused = false;
        SleepBlocker.KeepAwake();
        if (_hasPlayed) return;

        _hasPlayed = true;
        _log.LogDebug("Playback started {Ms} ms after Play", (long)(DateTime.UtcNow - _startedUtc).TotalMilliseconds);
        // A volume or delay set before playback starts doesn't always stick, so apply them now
        MediaPlayer.Volume = (int)Volume;
        MediaPlayer.Mute = IsMuted;
        if (SubtitleDelayMs != 0) MediaPlayer.SetSpuDelay(SubtitleDelayMs * 1000);

        foreach (var file in _subtitleFiles) _subtitleQueue.Enqueue(new PendingSubtitle(file, SelectWhenLoaded: false));
        LoadNextSubtitle();
        QueueTrackRefresh();
        ReadChapters();
    }

    private void OnPaused()
    {
        IsPlaying = false;
        IsPaused = true;
        SleepBlocker.AllowSleep();
        _ = SaveProgressAsync();
    }

    private async Task OnEndReachedAsync()
    {
        if (_switching) return;   // the previous episode's end, arriving late
        _ended = true;
        IsPlaying = false;
        ShowSkipIntro = false;
        _saveTimer.Stop();
        if (_item is { IsExtra: false })
        {
            try { await _state.SetWatchedAsync(_item.Kind, _item.Id, true); }
            catch (Exception ex) { _log.LogWarning(ex, "Marking {Kind} {Id} watched failed", _item.Kind, _item.Id); }
        }
        if (_stopped) return;

        if (NextEpisode is not null && _settings.Current.AutoPlayNextEpisode)
        {
            UpNextSecondsLeft = UpNextSeconds;
            IsUpNextCounting = true;
            IsUpNextVisible = true;
            _upNextTimer.Start();
        }
        else
        {
            CloseRequested?.Invoke();
        }
    }

    // ------------------------------------------------------------------ next episode

    private void OnUpNextTick()
    {
        if (!IsUpNextCounting) return;
        UpNextSecondsLeft--;
        if (UpNextSecondsLeft <= 0) _ = PlayNextEpisodeAsync();
    }

    /// <summary>Esc on the "Up next" card: stop counting, leave the card up.</summary>
    public void CancelUpNextCountdown()
    {
        _upNextTimer.Stop();
        IsUpNextCounting = false;
    }

    private void StopUpNext()
    {
        _upNextTimer.Stop();
        IsUpNextCounting = false;
        IsUpNextVisible = false;
    }

    /// <summary>
    /// Saves this episode and plays the next one in the same window, so a full screen player stays full screen.
    /// From the "Up next" card, the N key, or the Next episode button.
    /// </summary>
    [RelayCommand]
    private Task PlayNextEpisode() => PlayNextEpisodeAsync();

    private async Task PlayNextEpisodeAsync()
    {
        if (NextEpisode is not { } next || _switching || _stopped) return;
        _switching = true;
        try
        {
            _saveTimer.Stop();   // a save after the stop below would record position 0
            StopUpNext();
            await SaveItemAsync();

            var prepared = await _preparer.PrepareAsync(MediaKind.Episode, next.EpisodeId);
            if (_stopped) return;
            if (prepared.Request is not { } request)
            {
                _log.LogWarning("Can't play the next episode {Id}: {Error}", next.EpisodeId, prepared.Error);
                if (_ended) ErrorMessage = prepared.Error;
                else
                {
                    _saveTimer.Start();
                    ToastRequested?.Invoke("The next episode can't be played");
                }
                return;
            }

            // Stop waits for VLC's threads, which may need the UI thread meanwhile: never block it
            IsPlaying = false;
            await Task.Run(MediaPlayer.Stop);
            if (_stopped) return;
            Load(request);
            Start();
        }
        finally
        {
            _switching = false;
        }
    }

    // ------------------------------------------------------------------ seek bar previews

    private void LoadPreviews(PlayableInfo item)
    {
        _previewSheets.Clear();
        Previews = null;
        if (item.IsExtra) return;
        try
        {
            var file = new FileInfo(item.FilePath);
            if (_previews.Load(item.Kind, item.Id) is { } manifest && file.Exists && manifest.Matches(file.Length, file.LastWriteTimeUtc))
                Previews = manifest;
        }
        catch (Exception ex) { _log.LogDebug(ex, "No seek previews for {Path}", item.FilePath); }
    }

    /// <summary>The preview frame nearest before a position, or null when there are no previews.</summary>
    public BitmapSource? PreviewAt(long positionMs)
    {
        if (_item is null || Previews is not { } m || Trickplay.TileAt(m, positionMs) is not { } tile) return null;
        if (!_previewSheets.TryGetValue(tile.Sheet, out var sheet))
        {
            sheet = LoadSheet(_previews.SheetPath(_item.Kind, _item.Id, tile.Sheet));
            _previewSheets[tile.Sheet] = sheet;
        }
        if (sheet is null || tile.X + tile.Width > sheet.PixelWidth || tile.Y + tile.Height > sheet.PixelHeight) return null;
        var crop = new CroppedBitmap(sheet, new Int32Rect(tile.X, tile.Y, tile.Width, tile.Height));
        crop.Freeze();
        return crop;
    }

    private BitmapSource? LoadSheet(string path)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;   // read it all now, so the file isn't held open
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "Couldn't read seek preview sheet {Path}", path);
            return null;
        }
    }

    // ------------------------------------------------------------------ skip intro

    partial void OnTimeMsChanged(long value) =>
        ShowSkipIntro = _intro is { } intro && intro.Contains(value) && !_ended && ErrorMessage is null;

    partial void OnLengthMsChanged(long value)
    {
        if (value > 0 && _hasPlayed) ReadChapters();
    }

    /// <summary>Chapters for the seek bar, then the intro from them (or from the show's own times).</summary>
    private void ReadChapters()
    {
        var chapters = MediaPlayer.FullChapterDescriptions()
            .Select(c => new ChapterMark(c.Name, c.TimeOffset, c.Duration))
            .ToList();
        IReadOnlyList<ChapterMark> ordered = chapters.Count < 2 ? [] : chapters.OrderBy(c => c.StartMs).ToList();
        if (!ordered.SequenceEqual(ChapterList)) ChapterList = ordered;
        FindIntro(chapters);
    }

    /// <summary>The show's own intro times, else an intro chapter in the file. Episodes only.</summary>
    private void FindIntro(IReadOnlyList<ChapterMark> chapters)
    {
        if (_item is not { Kind: MediaKind.Episode, IsExtra: false } item) return;
        var intro = IntroFinder.Find(item.IntroStartMs, item.IntroEndMs, chapters, LengthMs);
        if (intro != _intro)
        {
            _intro = intro;
            if (intro is not null) _log.LogDebug("Intro from {Start} to {End}", DisplayText.Clock(intro.StartMs), DisplayText.Clock(intro.EndMs));
        }
        OnTimeMsChanged(TimeMs);
    }

    [RelayCommand]
    private void SkipIntro()
    {
        if (_intro is not { } intro || !ShowSkipIntro) return;
        SeekTo(intro.EndMs);
        ShowSkipIntro = false;
    }

    private void OnError()
    {
        IsPlaying = false;
        IsPaused = false;
        _saveTimer.Stop();
        ErrorMessage = "This file couldn't be played. It may be damaged, or in a format Layover can't read.";
        _log.LogWarning("LibVLC could not play {Path}", _item?.FilePath);
    }

    private async Task SaveProgressAsync()
    {
        // Before the first Playing event the player reports 0, which would wipe a resume point
        if (_item is null or { IsExtra: true } || !_hasPlayed || _ended || LengthMs <= 0) return;
        var position = MediaPlayer.Time;
        if (position < 0) return;
        try { await _state.SaveProgressAsync(_item.Kind, _item.Id, position, LengthMs); }
        catch (Exception ex) { _log.LogWarning(ex, "Saving progress failed"); }
    }

    // ------------------------------------------------------------------ transport

    [RelayCommand]
    private void TogglePlay()
    {
        if (_ended || ErrorMessage is not null) return;
        MediaPlayer.Pause();   // toggles
    }

    /// <param name="seconds">Negative to go back.</param>
    [RelayCommand]
    private void Skip(string seconds)
    {
        if (!int.TryParse(seconds, CultureInfo.InvariantCulture, out var s)) return;
        SkipBy(s);
    }

    public void SkipBy(int seconds)
    {
        if (LengthMs <= 0) return;
        SeekTo(TimeMs + seconds * 1000L);
        ToastRequested?.Invoke(seconds < 0 ? $"−{-seconds} s" : $"+{seconds} s");
    }

    public void SeekTo(long ms)
    {
        if (LengthMs <= 0) return;
        ms = Math.Clamp(ms, 0, Math.Max(0, LengthMs - 1000));
        MediaPlayer.Time = ms;
        TimeMs = ms;   // show it straight away; the player confirms a moment later
    }

    /// <summary>Page Down / Page Up: the next chapter, or this one's start (the one before, just after a start).</summary>
    public void JumpChapter(int direction)
    {
        if (LengthMs <= 0 || ChapterList.Count < 2) return;
        var target = direction > 0 ? Chapters.Next(ChapterList, TimeMs) : Chapters.Previous(ChapterList, TimeMs);
        if (target is not { } ms)
        {
            ToastRequested?.Invoke("Last chapter");
            return;
        }
        SeekTo(ms);
        if (Chapters.NameAt(ChapterList, ms) is { } name) ToastRequested?.Invoke(name);
    }

    [RelayCommand]
    private void ToggleMute()
    {
        IsMuted = !IsMuted;
        ToastRequested?.Invoke(IsMuted ? "Muted" : $"Volume {Volume:0}%");
    }

    public void ChangeVolume(int delta)
    {
        Volume = Math.Clamp(Volume + delta, 0, 100);
        IsMuted = false;
        ToastRequested?.Invoke($"Volume {Volume:0}%");
    }

    partial void OnVolumeChanged(double value)
    {
        if (_hasPlayed) MediaPlayer.Volume = (int)value;
    }

    partial void OnIsMutedChanged(bool value)
    {
        if (_hasPlayed) MediaPlayer.Mute = value;
    }

    // ------------------------------------------------------------------ tracks

    [RelayCommand]
    private void SelectAudio(TrackOption? track)
    {
        if (track is null) return;
        _userChoseAudio = true;
        MediaPlayer.SetAudioTrack(track.Id);
        ToastRequested?.Invoke($"Audio: {track.Name}");
        QueueTrackRefresh();
    }

    [RelayCommand]
    private void SelectSubtitle(TrackOption? track)
    {
        if (track is null) return;
        _userChoseSubtitle = true;
        var ok = MediaPlayer.SetSpu(track.Id);
        _log.LogDebug("Subtitle track {Id} chosen by the user (accepted: {Ok}, now {Spu})", track.Id, ok, MediaPlayer.Spu);
        ToastRequested?.Invoke(track.Id < 0 ? "Subtitles off" : $"Subtitles: {track.Name}");
        QueueTrackRefresh();
    }

    public void CycleSubtitle() => SelectSubtitle(Next(SubtitleTracks));

    public void CycleAudio()
    {
        if (AudioTracks.Count > 1) SelectAudio(Next(AudioTracks));
        else ToastRequested?.Invoke(AudioTracks.Count == 1 ? $"Audio: {AudioTracks[0].Name} (the only track)" : "No audio tracks");
    }

    [RelayCommand]
    private void ChangeSubtitleDelay(string deltaMs)
    {
        if (long.TryParse(deltaMs, CultureInfo.InvariantCulture, out var d)) ChangeSubtitleDelayBy(d);
    }

    public void ChangeSubtitleDelayBy(long deltaMs)
    {
        SubtitleDelayMs += deltaMs;
        ToastRequested?.Invoke($"Subtitle delay {SubtitleDelayText}");
    }

    partial void OnSubtitleDelayMsChanged(long value) => MediaPlayer.SetSpuDelay(value * 1000);   // LibVLC uses microseconds

    /// <summary>Adds a subtitle file picked by hand and switches to it once it has loaded.</summary>
    public void AddSubtitleFile(string path)
    {
        if (_item is null) return;
        _userChoseSubtitle = true;   // don't let the preferences switch away meanwhile

        var loaded = _externalTracks.FirstOrDefault(kv => SamePath(kv.Value.Path, path));
        if (loaded.Value is not null)
        {
            MediaPlayer.SetSpu(loaded.Key);
            ToastRequested?.Invoke($"Subtitles: {Path.GetFileName(path)}");
            return;
        }

        // Named after the video ("Movie.en.srt") it gets a language; otherwise it shows as its file name
        var file = SubtitleFinder.Match(_item.FilePath, path) ?? new SubtitleFileInfo(path, null, false, false);
        _subtitleQueue.Enqueue(new PendingSubtitle(file, SelectWhenLoaded: true));
        if (_hasPlayed) LoadNextSubtitle();
    }

    // ------------------------------------------------------------------ loading subtitle files

    private void LoadNextSubtitle()
    {
        if (_pendingSubtitle is not null || _stopped) return;
        while (_subtitleQueue.TryDequeue(out var next))
        {
            if (MediaPlayer.AddSlave(MediaSlaveType.Subtitle, new Uri(next.File.Path).AbsoluteUri, select: false))
            {
                _pendingSubtitle = next;
                _subtitleTimeout.Start();   // a file VLC can't open never raises ESAdded
                return;
            }
            SubtitleFailed(next);
        }
    }

    private void OnTrackAdded(TrackType type, int id)
    {
        if (type != TrackType.Text || _pendingSubtitle is not { } pending) return;
        _subtitleTimeout.Stop();
        _pendingSubtitle = null;
        _externalTracks[id] = pending.File;

        if (pending.SelectWhenLoaded)
        {
            MediaPlayer.SetSpu(id);
            ToastRequested?.Invoke($"Subtitles: {Path.GetFileName(pending.File.Path)}");
        }
        LoadNextSubtitle();
    }

    private void OnSubtitleLoadTimedOut()
    {
        _subtitleTimeout.Stop();
        if (_pendingSubtitle is { } pending) SubtitleFailed(pending);
        _pendingSubtitle = null;
        LoadNextSubtitle();
    }

    private void SubtitleFailed(PendingSubtitle sub)
    {
        _log.LogWarning("Couldn't load subtitles {Path}", sub.File.Path);
        if (sub.SelectWhenLoaded) ToastRequested?.Invoke("That subtitle file couldn't be loaded");
    }

    private static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static TrackOption? Next(IList<TrackOption> tracks)
    {
        if (tracks.Count == 0) return null;
        var current = tracks.ToList().FindIndex(t => t.IsCurrent);
        return tracks[(current + 1) % tracks.Count];
    }

    // Track events arrive in bursts (one per stream at start), so rebuild the menus once per burst
    private void QueueTrackRefresh()
    {
        if (_tracksRefreshQueued || _stopped) return;
        _tracksRefreshQueued = true;
        _ui.BeginInvoke(RefreshTracks, DispatcherPriority.Background);
    }

    private void RefreshTracks()
    {
        _tracksRefreshQueued = false;
        if (_stopped) return;

        using var media = MediaPlayer.Media;   // a new reference each time: dispose it
        var info = (media?.Tracks ?? []).GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        var prefs = _settings.Current;

        // Audio
        var audio = MediaPlayer.AudioTrackDescription.Where(d => d.Id >= 0)
            .Select(d => info.TryGetValue(d.Id, out var t) ? TrackCandidate.Embedded(d.Id, t.Language, t.Description)
                                                            : new TrackCandidate(d.Id, null, d.Name))
            .ToList();
        if (!_userChoseAudio)
        {
            // Last time's pick for this item, else the preferred language, else whatever VLC chose
            var wanted = _saved.AudioTrackId is { } savedId && audio.Any(a => a.Id == savedId)
                ? savedId
                : TrackChooser.Audio(audio, prefs.PreferredAudioLanguage);
            if (wanted is { } a && a != MediaPlayer.AudioTrack)
            {
                MediaPlayer.SetAudioTrack(a);
                _log.LogDebug("Audio track {Id} chosen automatically", a);
            }
        }
        var currentAudio = MediaPlayer.AudioTrack;
        var audioNames = MediaFormat.Disambiguate(audio.Select((c, i) => info.TryGetValue(c.Id, out var t)
            ? MediaFormat.AudioTrackName(t.Language, t.Description, MediaFormat.FourCC(t.Codec), (int)t.Data.Audio.Channels, i + 1)
            : c.Description ?? $"Track {i + 1}").ToList());
        Replace(AudioTracks, audio.Select((c, i) => new TrackOption(c.Id, audioNames[i], c.Id == currentAudio)));
        OnPropertyChanged(nameof(HasNoAudioTracks));

        // Subtitles. Files we added are described by our own parse of their names, not by VLC's.
        var subs = MediaPlayer.SpuDescription.Where(d => d.Id >= 0).OrderBy(d => d.Id)
            .Select(d => _externalTracks.TryGetValue(d.Id, out var f)
                ? new TrackCandidate(d.Id, f.Language, null, IsExternal: true, IsForced: f.Forced, IsSdh: f.Sdh)
                : info.TryGetValue(d.Id, out var t) ? TrackCandidate.Embedded(d.Id, t.Language, t.Description)
                                                    : new TrackCandidate(d.Id, null, d.Name))
            .ToList();
        if (!_userChoseSubtitle)
        {
            var spoken = info.TryGetValue(currentAudio, out var playing) ? playing.Language : null;
            var wanted = SavedSubtitle(subs) ?? TrackChooser.Subtitle(subs, prefs.PreferredSubtitleLanguage, spoken);
            // VLC also switches on tracks by itself (an MKV's default flag), so this runs on every refresh
            if (wanted != MediaPlayer.Spu)
            {
                MediaPlayer.SetSpu(wanted);
                _log.LogDebug("Subtitle track {Id} chosen automatically", wanted);
            }
        }
        var subNames = MediaFormat.Disambiguate(subs.Select((c, i) => c.IsExternal
            ? MediaFormat.SubtitleTrackName(c.Language, ExternalLabel(_externalTracks[c.Id]), true, i + 1)
            : info.TryGetValue(c.Id, out var t) ? MediaFormat.SubtitleTrackName(t.Language, t.Description, false, i + 1)
                                                : c.Description ?? $"Track {i + 1}").ToList());
        var currentSpu = MediaPlayer.Spu;
        Replace(SubtitleTracks, subs.Select((d, i) => new TrackOption(d.Id, subNames[i], d.Id == currentSpu))
                                    .Prepend(new TrackOption(-1, "Off", currentSpu < 0)));
    }

    /// <summary>The subtitle track the user picked for this item last time, if it is still there.</summary>
    private int? SavedSubtitle(IReadOnlyList<TrackCandidate> subs)
    {
        // A file: matched by path, since its track id depends on the order the files load in. Until it has
        // loaded (or if it's gone) the preferences decide.
        if (_saved.ExternalSubtitlePath is { } path)
            return _externalTracks.Where(kv => SamePath(kv.Value.Path, path)).Select(kv => (int?)kv.Key).FirstOrDefault();

        return _saved.SubtitleTrackId switch
        {
            < 0 => TrackChooser.Off,
            { } id when subs.Any(s => s.Id == id && !s.IsExternal) => id,
            _ => null,
        };
    }

    /// <summary>"Forced" or "SDH" for a subtitle file; its file name when it has no language.</summary>
    private static string? ExternalLabel(SubtitleFileInfo file) =>
        file.Forced ? "Forced" : file.Sdh ? "SDH" : file.Language is null ? Path.GetFileName(file.Path) : null;

    private static void Replace(ObservableCollection<TrackOption> target, IEnumerable<TrackOption> items)
    {
        var list = items.ToList();
        if (target.SequenceEqual(list)) return;
        target.Clear();
        foreach (var item in list) target.Add(item);
    }

    /// <summary>"0 ms", "+300 ms", "−1.2 s".</summary>
    internal static string FormatDelay(long ms)
    {
        if (ms == 0) return "0 ms";
        var sign = ms > 0 ? "+" : "−";
        var abs = Math.Abs(ms);
        return abs < 1000
            ? $"{sign}{abs} ms"
            : $"{sign}{(abs / 1000.0).ToString("0.0#", CultureInfo.CurrentCulture)} s";
    }
}
