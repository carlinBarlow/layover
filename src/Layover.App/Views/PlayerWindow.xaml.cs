using System.ComponentModel;
using System.IO;   // WPF projects leave System.IO out of implicit usings
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;
using Layover.App.Interop;
using Layover.App.ViewModels;
using Layover.Core;
using Layover.Core.Services;
using Microsoft.Win32;

namespace Layover.App.Views;

/// <summary>
/// The player: full screen by default, controls that fade out while playing, and the keyboard shortcuts from
/// the plan. It can also shrink to a mini player that stays on top while you browse. Playback itself is in
/// <see cref="PlayerViewModel"/>.
/// </summary>
public partial class PlayerWindow : Window
{
    private enum Mode { Fullscreen, Windowed, Mini }

    private readonly PlayerViewModel _vm;
    private readonly ISettingsService _settings;
    private readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private Window? _overlayWindow;   // LibVLCSharp's transparent window that holds the controls
    private Point? _lastMouse;
    private Mode _mode, _modeBeforeMini = Mode.Fullscreen;
    private Rect? _windowedBounds;   // the normal window's place, kept while full screen or mini
    private bool _started, _closeStarted, _closeAllowed, _hasBeenMini;
    private bool _seekDragging, _seekFromPlayer;

    public PlayerWindow(PlayerViewModel vm, ISettingsService settings)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        _settings = settings;

        _hideTimer.Tick += (_, _) => HideControls();
        Video.Loaded += Video_Loaded;
        Overlay.Loaded += Overlay_Loaded;
        PreviewKeyDown += OnKey;
        vm.PropertyChanged += Vm_PropertyChanged;
        vm.ToastRequested += ShowToast;
        vm.CloseRequested += () => _ = CloseAndWaitAsync();

        SetMode(Mode.Fullscreen);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBar.Apply(this, Colors.Black);   // seen when leaving full screen
    }

    // The MediaPlayer can only be attached once the VideoView has created its native window
    private void Video_Loaded(object sender, RoutedEventArgs e)
    {
        if (_started) return;
        _started = true;
        Video.MediaPlayer = _vm.MediaPlayer;
        _vm.Start();
        ShowControls();
    }

    // Clicking a control activates the overlay window, so keys then arrive there instead of here
    private void Overlay_Loaded(object sender, RoutedEventArgs e)
    {
        var host = GetWindow(Overlay);
        if (host is null || host == this || host == _overlayWindow) return;
        _overlayWindow = host;
        host.PreviewKeyDown += OnKey;
    }

    // ------------------------------------------------------------------ closing

    /// <summary>Saves progress, stops, and closes. Completes once the window has closed.</summary>
    public Task CloseAndWaitAsync()
    {
        if (!_closeStarted)
        {
            _closeStarted = true;
            _ = CloseSequenceAsync();
        }
        return _closed.Task;
    }

    private async Task CloseSequenceAsync()
    {
        _hideTimer.Stop();
        if (_mode == Mode.Mini) RememberMiniBounds();
        // Hand focus back to the library first; otherwise Windows activates whatever window is next (another app)
        Owner?.Activate();
        Hide();   // feels instant; saving and stopping finish behind the scenes
        await _vm.StopAndSaveAsync();
        _closeAllowed = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_closeAllowed) return;
        // Title bar X or Alt+F4: save first. Close() can't be called again from inside Closing, so queue it.
        e.Cancel = true;
        Dispatcher.BeginInvoke(() => CloseAndWaitAsync());
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _hideTimer.Stop();
        _vm.PropertyChanged -= Vm_PropertyChanged;
        Video.Dispose();
        _vm.Dispose();
        _closed.TrySetResult();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => _ = CloseAndWaitAsync();

    // ------------------------------------------------------------------ full screen, window, mini player

    // No title bar in the mini player; the frame left round the video is the resize border
    private static readonly WindowChrome MiniChrome = new()
    {
        CaptionHeight = 0, ResizeBorderThickness = new Thickness(MiniFrame), GlassFrameThickness = new Thickness(0),
        CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false,
    };
    private const double MiniFrame = 5;
    private static readonly Brush MiniFrameBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x2A, 0x2E, 0x38)));

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }

    private void SetMode(Mode mode)
    {
        if (_started && mode == _mode) return;
        var from = _mode;
        if (from == Mode.Windowed && WindowState == WindowState.Normal) _windowedBounds = new Rect(Left, Top, Width, Height);
        if (from == Mode.Mini && _started) RememberMiniBounds();

        _mode = mode;
        _vm.IsFullscreen = mode == Mode.Fullscreen;
        _vm.IsMini = mode == Mode.Mini;
        ApplyMiniLayout(mode == Mode.Mini);

        switch (mode)
        {
            case Mode.Fullscreen:
                WindowChrome.SetWindowChrome(this, null);
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                // Going through Normal makes a borderless maximized window cover the taskbar too
                if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
                WindowState = WindowState.Maximized;
                Topmost = true;
                break;

            case Mode.Windowed:
                WindowChrome.SetWindowChrome(this, null);
                Topmost = false;
                WindowStyle = WindowStyle.SingleBorderWindow;
                ResizeMode = ResizeMode.CanResize;
                WindowState = WindowState.Normal;
                if (_windowedBounds is { } b) (Left, Top, Width, Height) = (b.Left, b.Top, b.Width, b.Height);
                else if (_hasBeenMini)
                {
                    // Windows would restore the mini player's bounds here, so start from a normal size instead
                    var c = MiniPlayer.Centre(WorkAreas(), Left + Width / 2, Top + Height / 2, 1280, 720);
                    (Left, Top, Width, Height) = (c.Left, c.Top, c.Width, c.Height);
                }
                break;

            case Mode.Mini:
                _modeBeforeMini = from;
                _hasBeenMini = true;
                CloseMenus();
                var centre = new Point(Left + Width / 2, Top + Height / 2);
                if (WindowState != WindowState.Normal)
                {
                    centre = new Point(RestoreBounds.Left + RestoreBounds.Width / 2, RestoreBounds.Top + RestoreBounds.Height / 2);
                    WindowState = WindowState.Normal;
                }
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.CanResize;
                WindowChrome.SetWindowChrome(this, MiniChrome);
                var s = _settings.Current;
                ScreenRect? saved = s.MiniPlayerLeft is { } l && s.MiniPlayerTop is { } t
                    ? new ScreenRect(l, t, s.MiniPlayerWidth, s.MiniPlayerHeight) : null;
                var place = MiniPlayer.Place(saved, WorkAreas(), centre.X, centre.Y);
                (Left, Top, Width, Height) = (place.Left, place.Top, place.Width, place.Height);
                Topmost = true;
                break;
        }
        // Let the library take the keyboard while the mini player plays in its corner
        if (mode == Mode.Mini) Owner?.Activate();
        ShowControls();
    }

    /// <summary>Smaller limits, a frame to grab for resizing, and the compact controls.</summary>
    private void ApplyMiniLayout(bool mini)
    {
        MinWidth = mini ? MiniPlayer.MinWidth : 640;
        MinHeight = mini ? MiniPlayer.MinHeight : 360;
        Video.Margin = new Thickness(mini ? MiniFrame : 0);
        Background = mini ? MiniFrameBrush : Brushes.Black;

        TopBar.Visibility = BottomBar.Visibility = mini ? Visibility.Collapsed : Visibility.Visible;
        MiniBar.Visibility = mini ? Visibility.Visible : Visibility.Collapsed;
        Toast.Margin = new Thickness(0, mini ? 48 : 110, 0, 0);

        // The panels sized for a big screen shrink to fit in the corner
        Transform scale = mini ? new ScaleTransform(0.6, 0.6) : Transform.Identity;
        foreach (var panel in new FrameworkElement[] { UpNextCard, ErrorCard, SkipIntroButton })
            panel.LayoutTransform = scale;
        UpNextCard.Margin = mini ? new Thickness(0, 0, 8, 8) : new Thickness(0, 0, 32, 132);
        SkipIntroButton.Margin = mini ? new Thickness(0, 0, 10, 30) : new Thickness(0, 0, 32, 132);
    }

    private List<ScreenRect> WorkAreas() => Monitors.WorkAreas(1 / VisualTreeHelper.GetDpi(this).DpiScaleX);

    private void RememberMiniBounds()
    {
        if (WindowState != WindowState.Normal) return;
        var s = _settings.Current;
        (s.MiniPlayerLeft, s.MiniPlayerTop, s.MiniPlayerWidth, s.MiniPlayerHeight) = (Left, Top, Width, Height);
        _ = SaveSettingsAsync();
    }

    private async Task SaveSettingsAsync()
    {
        try { await _settings.SaveAsync(); }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Saving the mini player position failed"); }
    }

    private void ToggleFullscreen() => SetMode(_mode == Mode.Fullscreen ? Mode.Windowed : Mode.Fullscreen);

    private void ToggleMini() => SetMode(_mode == Mode.Mini ? _modeBeforeMini : Mode.Mini);

    private void Fullscreen_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();

    private void Mini_Click(object sender, RoutedEventArgs e) => ToggleMini();

    // ------------------------------------------------------------------ controls that hide themselves

    private void Overlay_MouseMove(object sender, MouseEventArgs e)
    {
        // MouseMove also fires for tiny jitter while the mouse rests; ignore moves under 3 px
        var p = e.GetPosition(Overlay);
        if (_lastMouse is { } last && Math.Abs(p.X - last.X) < 3 && Math.Abs(p.Y - last.Y) < 3) return;
        _lastMouse = p;
        ShowControls();
    }

    private UIElement[] Bars => _mode == Mode.Mini ? [MiniBar] : [TopBar, BottomBar];

    private void ShowControls()
    {
        foreach (var bar in Bars) FadeTo(bar, 1);
        Overlay.Cursor = null;
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    private void HideControls()
    {
        _hideTimer.Stop();
        // Stay visible while paused, while a menu is open, or while the mouse is on the controls
        if (!_vm.IsPlaying || IsMenuOpen || _seekDragging || Bars.Any(b => b.IsMouseOver))
        {
            _hideTimer.Start();
            return;
        }
        foreach (var bar in Bars) FadeTo(bar, 0);
        Overlay.Cursor = Cursors.None;
    }

    private static void FadeTo(UIElement element, double opacity)
    {
        // Hidden controls mustn't catch clicks meant for the video
        element.IsHitTestVisible = opacity > 0;
        element.BeginAnimation(OpacityProperty,
            new DoubleAnimation(opacity, TimeSpan.FromMilliseconds(opacity > 0 ? 150 : 400)));
    }

    private void ShowToast(string text)
    {
        ToastText.Text = text;
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1400))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1800))));
        Toast.BeginAnimation(OpacityProperty, fade);
    }

    private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            // Set the slider from code rather than binding it, so player updates can be told apart from the user
            case nameof(PlayerViewModel.LengthMs):
                SetSeekFromPlayer(() => Seek.Maximum = Math.Max(0, _vm.LengthMs));
                DrawChapterMarks();
                break;
            case nameof(PlayerViewModel.ChapterList):
                DrawChapterMarks();
                break;
            case nameof(PlayerViewModel.TimeMs) when !_seekDragging:
                SetSeekFromPlayer(() => Seek.Value = _vm.TimeMs);
                break;
            case nameof(PlayerViewModel.IsPlaying):
            case nameof(PlayerViewModel.ErrorMessage):
                ShowControls();
                break;
        }
    }

    // ------------------------------------------------------------------ mouse on the video

    private void Overlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource != Overlay) return;   // a click on the bars or a menu is theirs
        e.Handled = true;
        if (CloseMenus()) return;                  // the first click outside a menu only closes it

        if (_mode == Mode.Mini && e.ClickCount == 1)
        {
            // Drag the mini player around by its video; a click that doesn't move it plays or pauses
            var before = new Point(Left, Top);
            try { DragMove(); } catch (InvalidOperationException) { }
            if (Math.Abs(Left - before.X) + Math.Abs(Top - before.Y) < 2) _vm.TogglePlayCommand.Execute(null);
            else RememberMiniBounds();
            return;
        }

        _vm.TogglePlayCommand.Execute(null);
        // A double click toggles full screen (or leaves the mini player); the first click of it already paused,
        // so this second toggle resumes
        if (e.ClickCount == 2)
        {
            if (_mode == Mode.Mini) ToggleMini();
            else ToggleFullscreen();
        }
    }

    // The mini player hides its controls as soon as the mouse leaves it
    private void Overlay_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_mode == Mode.Mini && _vm.IsPlaying) HideControls();
    }

    private void Overlay_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        _vm.ChangeVolume(e.Delta > 0 ? 5 : -5);
        e.Handled = true;
    }

    // ------------------------------------------------------------------ seek bar

    private void SetSeekFromPlayer(Action change)
    {
        _seekFromPlayer = true;
        try { change(); }
        finally { _seekFromPlayer = false; }
    }

    private void Seek_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        // A click on the bar moves the value straight there (IsMoveToPointEnabled); a drag seeks when released
        if (_seekFromPlayer || _seekDragging) return;
        _vm.SeekTo((long)e.NewValue);
    }

    private void Seek_DragStarted(object sender, DragStartedEventArgs e) => _seekDragging = true;

    private void Seek_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        _seekDragging = false;
        _vm.SeekTo((long)Seek.Value);
    }

    // The thumb's centre travels between half a thumb in from each end
    private const double SeekThumbHalf = 8;

    private void Seek_SizeChanged(object sender, SizeChangedEventArgs e) => DrawChapterMarks();

    /// <summary>A 2 px gap in the bar at each chapter start.</summary>
    private void DrawChapterMarks()
    {
        ChapterMarks.Children.Clear();
        var marks = Chapters.Marks(_vm.ChapterList, _vm.LengthMs);
        if (marks.Count == 0 || Seek.ActualWidth <= 0) return;
        var usable = Math.Max(1, Seek.ActualWidth - 2 * SeekThumbHalf);
        var gap = (Brush)FindResource("ChapterGapBrush");
        foreach (var mark in marks)
        {
            var notch = new System.Windows.Shapes.Rectangle { Width = 2, Height = 4, Fill = gap };
            Canvas.SetLeft(notch, SeekThumbHalf + (double)mark.StartMs / _vm.LengthMs * usable - 1);
            Canvas.SetTop(notch, (Seek.ActualHeight - 4) / 2);
            ChapterMarks.Children.Add(notch);
        }
    }

    private void Seek_MouseMove(object sender, MouseEventArgs e)
    {
        if (_vm.LengthMs <= 0) return;
        const double half = SeekThumbHalf;
        var usable = Math.Max(1, Seek.ActualWidth - 2 * half);
        var x = Math.Clamp(e.GetPosition(Seek).X, half, half + usable);
        var ms = (long)((x - half) / usable * _vm.LengthMs);
        SeekPreviewText.Text = Chapters.NameAt(_vm.ChapterList, ms) is { } chapter
            ? $"{DisplayText.Clock(ms)} · {chapter}"
            : DisplayText.Clock(ms);
        var frame = _vm.PreviewAt(ms);
        SeekPreviewImage.Source = frame;
        SeekPreviewFrame.Visibility = frame is null ? Visibility.Collapsed : Visibility.Visible;
        SeekPreview.Visibility = Visibility.Visible;
        SeekPreview.UpdateLayout();
        Canvas.SetLeft(SeekPreview, x - SeekPreview.ActualWidth / 2);
    }

    private void Seek_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_seekDragging) SeekPreview.Visibility = Visibility.Collapsed;
    }

    // ------------------------------------------------------------------ track menus

    private bool IsMenuOpen => SubtitleMenu.Visibility == Visibility.Visible || AudioMenu.Visibility == Visibility.Visible;

    private void SubtitlesButton_Click(object sender, RoutedEventArgs e) => ToggleMenu(SubtitleMenu, AudioMenu);

    private void AudioButton_Click(object sender, RoutedEventArgs e) => ToggleMenu(AudioMenu, SubtitleMenu);

    private static void ToggleMenu(UIElement menu, UIElement other)
    {
        other.Visibility = Visibility.Collapsed;
        menu.Visibility = menu.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Closes any open menu. True if one was open.</summary>
    private bool CloseMenus()
    {
        var wasOpen = IsMenuOpen;
        SubtitleMenu.Visibility = Visibility.Collapsed;
        AudioMenu.Visibility = Visibility.Collapsed;
        return wasOpen;
    }

    private void LoadSubtitle_Click(object sender, RoutedEventArgs e)
    {
        CloseMenus();
        var dialog = new OpenFileDialog
        {
            Title = "Load subtitles",
            Filter = "Subtitle files|*.srt;*.ass;*.ssa;*.vtt;*.sub;*.idx|All files|*.*",
            InitialDirectory = _vm.MediaFolder is { } folder && Directory.Exists(folder) ? folder : "",
        };
        // Owned by the overlay so the dialog appears above a full screen player
        if (dialog.ShowDialog(_overlayWindow ?? this) == true) _vm.AddSubtitleFile(dialog.FileName);
    }

    // ------------------------------------------------------------------ keyboard (docs/PLAN.md, keyboard shortcuts)

    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // Alt+F4 in the overlay window would close only the overlay; close the whole player instead
        if (key == Key.F4 && Keyboard.Modifiers == ModifierKeys.Alt)
        {
            e.Handled = true;
            _ = CloseAndWaitAsync();
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        if (HandleKey(key)) e.Handled = true;
    }

    /// <summary>One of the player's shortcuts; false for a key it doesn't use.</summary>
    private bool HandleKey(Key key)
    {
        // The "Up next" card: Enter or Space plays now, the first Esc only stops the countdown
        if (_vm.IsUpNextVisible)
        {
            if (key is Key.Enter or Key.Space)
            {
                _vm.PlayNextEpisodeCommand.Execute(null);
                return true;
            }
            if (key == Key.Escape && _vm.IsUpNextCounting)
            {
                _vm.CancelUpNextCountdown();
                return true;
            }
        }

        switch (key)
        {
            case Key.Enter when _vm.ShowSkipIntro: _vm.SkipIntroCommand.Execute(null); break;
            case Key.N when _vm.HasNextEpisode: _vm.PlayNextEpisodeCommand.Execute(null); break;
            case Key.Space or Key.K: _vm.TogglePlayCommand.Execute(null); break;
            case Key.PageDown: _vm.JumpChapter(1); break;
            case Key.PageUp: _vm.JumpChapter(-1); break;
            case Key.Left: _vm.SkipBy(-10); break;
            case Key.Right: _vm.SkipBy(10); break;
            case Key.J: _vm.SkipBy(-30); break;
            case Key.L: _vm.SkipBy(30); break;
            case Key.Up: _vm.ChangeVolume(5); break;
            case Key.Down: _vm.ChangeVolume(-5); break;
            case Key.M: _vm.ToggleMuteCommand.Execute(null); break;
            case Key.F: ToggleFullscreen(); break;
            case Key.I: ToggleMini(); break;
            case Key.S: _vm.CycleSubtitle(); break;
            case Key.A: _vm.CycleAudio(); break;
            case Key.G: _vm.ChangeSubtitleDelayBy(-100); break;
            case Key.H: _vm.ChangeSubtitleDelayBy(100); break;
            case Key.Escape:
                if (CloseMenus()) break;
                if (_mode == Mode.Fullscreen) SetMode(Mode.Windowed);
                else _ = CloseAndWaitAsync();
                break;
            default: return false;
        }
        ShowControls();
        return true;
    }

    /// <summary>
    /// A controller press: A plays or pauses (or skips the intro), B closes, the D-pad skips and sets the volume,
    /// the bumpers jump between chapters (or 30 seconds without chapters), the triggers skip 30 seconds,
    /// X and Y change the audio and subtitles, Start toggles full screen and View the mini player.
    /// </summary>
    public void HandlePad(PadButton button)
    {
        var hasChapters = _vm.ChapterList.Count >= 2;
        switch (button)
        {
            case PadButton.A: HandleKey(_vm.ShowSkipIntro && !_vm.IsUpNextVisible ? Key.Enter : Key.Space); break;
            case PadButton.B:
                // An open menu or the Up next countdown takes the first press, like Esc
                if (IsMenuOpen || (_vm.IsUpNextVisible && _vm.IsUpNextCounting)) HandleKey(Key.Escape);
                else _ = CloseAndWaitAsync();
                break;
            case PadButton.X: HandleKey(Key.A); break;
            case PadButton.Y: HandleKey(Key.S); break;
            case PadButton.Left: HandleKey(Key.Left); break;
            case PadButton.Right: HandleKey(Key.Right); break;
            case PadButton.Up: HandleKey(Key.Up); break;
            case PadButton.Down: HandleKey(Key.Down); break;
            case PadButton.LeftShoulder: HandleKey(hasChapters ? Key.PageUp : Key.J); break;
            case PadButton.RightShoulder: HandleKey(hasChapters ? Key.PageDown : Key.L); break;
            case PadButton.LeftTrigger: HandleKey(Key.J); break;
            case PadButton.RightTrigger: HandleKey(Key.L); break;
            case PadButton.Start: HandleKey(Key.F); break;
            case PadButton.Back: HandleKey(Key.I); break;
        }
    }

    /// <summary>Brings the player back from the mini player and gives it the keyboard.</summary>
    public void ShowFullPlayer()
    {
        if (_mode == Mode.Mini) SetMode(_modeBeforeMini);
        Activate();
    }
}
