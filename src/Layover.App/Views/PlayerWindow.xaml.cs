using System.ComponentModel;
using System.IO;   // WPF projects leave System.IO out of implicit usings
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Layover.App.Interop;
using Layover.App.ViewModels;
using Layover.Core;
using Microsoft.Win32;

namespace Layover.App.Views;

/// <summary>
/// The player: full screen by default, controls that fade out while playing, and the keyboard shortcuts from
/// the plan. Playback itself is in <see cref="PlayerViewModel"/>.
/// </summary>
public partial class PlayerWindow : Window
{
    private readonly PlayerViewModel _vm;
    private readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private Window? _overlayWindow;   // LibVLCSharp's transparent window that holds the controls
    private Point? _lastMouse;
    private bool _isFullscreen, _started, _closeStarted, _closeAllowed;
    private bool _seekDragging, _seekFromPlayer;

    public PlayerWindow(PlayerViewModel vm)
    {
        InitializeComponent();
        DataContext = _vm = vm;

        _hideTimer.Tick += (_, _) => HideControls();
        Video.Loaded += Video_Loaded;
        Overlay.Loaded += Overlay_Loaded;
        PreviewKeyDown += OnKey;
        vm.PropertyChanged += Vm_PropertyChanged;
        vm.ToastRequested += ShowToast;
        vm.CloseRequested += () => _ = CloseAndWaitAsync();

        SetFullscreen(true);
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

    // ------------------------------------------------------------------ full screen

    private void SetFullscreen(bool on)
    {
        _isFullscreen = on;
        _vm.IsFullscreen = on;
        if (on)
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            // Going through Normal makes a borderless maximized window cover the taskbar too
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            WindowState = WindowState.Maximized;
            Topmost = true;
        }
        else
        {
            Topmost = false;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = WindowState.Normal;
        }
    }

    private void ToggleFullscreen() => SetFullscreen(!_isFullscreen);

    private void Fullscreen_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();

    // ------------------------------------------------------------------ controls that hide themselves

    private void Overlay_MouseMove(object sender, MouseEventArgs e)
    {
        // MouseMove also fires for tiny jitter while the mouse rests; ignore moves under 3 px
        var p = e.GetPosition(Overlay);
        if (_lastMouse is { } last && Math.Abs(p.X - last.X) < 3 && Math.Abs(p.Y - last.Y) < 3) return;
        _lastMouse = p;
        ShowControls();
    }

    private void ShowControls()
    {
        FadeTo(TopBar, 1);
        FadeTo(BottomBar, 1);
        Overlay.Cursor = null;
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    private void HideControls()
    {
        _hideTimer.Stop();
        // Stay visible while paused, while a menu is open, or while the mouse is on the controls
        if (!_vm.IsPlaying || IsMenuOpen || _seekDragging || BottomBar.IsMouseOver || TopBar.IsMouseOver)
        {
            _hideTimer.Start();
            return;
        }
        FadeTo(TopBar, 0);
        FadeTo(BottomBar, 0);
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

        _vm.TogglePlayCommand.Execute(null);
        // A double click toggles full screen; the first click of it already paused, so this second toggle resumes
        if (e.ClickCount == 2) ToggleFullscreen();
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

    private void Seek_MouseMove(object sender, MouseEventArgs e)
    {
        if (_vm.LengthMs <= 0) return;
        // The thumb's centre travels between half a thumb in from each end
        const double half = 8;
        var usable = Math.Max(1, Seek.ActualWidth - 2 * half);
        var x = Math.Clamp(e.GetPosition(Seek).X, half, half + usable);
        SeekPreviewText.Text = DisplayText.Clock((long)((x - half) / usable * _vm.LengthMs));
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

        // The "Up next" card: Enter or Space plays now, the first Esc only stops the countdown
        if (_vm.IsUpNextVisible)
        {
            if (key is Key.Enter or Key.Space)
            {
                e.Handled = true;
                _vm.PlayNextEpisodeCommand.Execute(null);
                return;
            }
            if (key == Key.Escape && _vm.IsUpNextCounting)
            {
                e.Handled = true;
                _vm.CancelUpNextCountdown();
                return;
            }
        }

        switch (key)
        {
            case Key.Enter when _vm.ShowSkipIntro: _vm.SkipIntroCommand.Execute(null); break;
            case Key.N when _vm.HasNextEpisode: _vm.PlayNextEpisodeCommand.Execute(null); break;
            case Key.Space or Key.K: _vm.TogglePlayCommand.Execute(null); break;
            case Key.Left: _vm.SkipBy(-10); break;
            case Key.Right: _vm.SkipBy(10); break;
            case Key.J: _vm.SkipBy(-30); break;
            case Key.L: _vm.SkipBy(30); break;
            case Key.Up: _vm.ChangeVolume(5); break;
            case Key.Down: _vm.ChangeVolume(-5); break;
            case Key.M: _vm.ToggleMuteCommand.Execute(null); break;
            case Key.F: ToggleFullscreen(); break;
            case Key.S: _vm.CycleSubtitle(); break;
            case Key.A: _vm.CycleAudio(); break;
            case Key.G: _vm.ChangeSubtitleDelayBy(-100); break;
            case Key.H: _vm.ChangeSubtitleDelayBy(100); break;
            case Key.Escape:
                if (CloseMenus()) break;
                if (_isFullscreen) SetFullscreen(false);
                else _ = CloseAndWaitAsync();
                break;
            default: return;
        }
        e.Handled = true;
        ShowControls();
    }
}
