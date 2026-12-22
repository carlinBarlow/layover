using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Layover.App.Interop;
using Layover.App.Playback;
using Layover.App.Services;
using Layover.App.ViewModels;
using Layover.Core;
using Layover.Core.Services;

namespace Layover.App.Views;

public partial class ShellWindow : Window
{
    private readonly ShellViewModel _vm;
    private readonly IPlaybackLauncher _player;
    private readonly ISettingsService _settings;
    private readonly DriveMonitor _drives;

    public ShellWindow(ShellViewModel vm, IPlaybackLauncher player, ISettingsService settings, DriveMonitor drives)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        _player = player;
        _settings = settings;
        _drives = drives;
        Width = settings.Current.WindowWidth;
        Height = settings.Current.WindowHeight;
        RestorePlacement();   // before Show, so the window opens in place rather than jumping there
    }

    // Closing the app while a video plays: let the player save its position first
    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        if (_player.IsPlayerOpen)
        {
            e.Cancel = true;
            await _player.CloseAsync();
            Close();
            return;
        }
        RememberPlacement();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBar.Apply(this, (Color)FindResource("BgColor"));

        // Drives plugged in or pulled out: check the libraries straight away rather than at the next poll
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WndProc);
    }

    // Startup timing for the performance pass: the empty shell is on screen from here, before the database is ready
    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        Serilog.Log.Information("Window painted {Ms} ms after launch", App.SinceLaunch());
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_DEVICECHANGE = 0x0219;
        if (msg == WM_DEVICECHANGE) _drives.CheckSoon();
        return IntPtr.Zero;
    }

    // ------------------------------------------------------------------ size and position

    private void RestorePlacement()
    {
        var s = _settings.Current;
        if (s.WindowLeft is { } left && s.WindowTop is { } top)
        {
            // Before the window exists this is the system DPI. Mixed DPI monitors make it approximate,
            // which Restore's clamping absorbs.
            var dipsPerPixel = 1 / VisualTreeHelper.GetDpi(this).DpiScaleX;
            var saved = new ScreenRect(left, top, s.WindowWidth, s.WindowHeight);
            if (WindowPlacement.Restore(saved, Monitors.WorkAreas(dipsPerPixel), MinWidth, MinHeight) is { } fit)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                (Left, Top, Width, Height) = (fit.Left, fit.Top, fit.Width, fit.Height);
            }
        }
        if (s.WindowMaximized) WindowState = WindowState.Maximized;
    }

    private void RememberPlacement()
    {
        // RestoreBounds is the normal size even while maximized or minimized
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (bounds.IsEmpty) return;
        var s = _settings.Current;
        (s.WindowLeft, s.WindowTop, s.WindowWidth, s.WindowHeight) = (bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        s.WindowMaximized = WindowState == WindowState.Maximized;
        // Saved on the thread pool and waited for: the app is about to exit, and blocking here on a task
        // that wants this thread back would deadlock
        try { Task.Run(_settings.SaveAsync).Wait(TimeSpan.FromSeconds(2)); }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Saving the window position failed"); }
    }

    // Mouse "back" side button
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton == MouseButton.XButton1 && _vm.GoBackCommand.CanExecute(null))
        {
            _vm.GoBackCommand.Execute(null);
            e.Handled = true;
        }
    }

    // Bubbling KeyDown, not PreviewKeyDown: a focused TextBox handles Backspace itself
    // (deleting text) and marks it handled, so it never reaches here while typing
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Back && _vm.GoBackCommand.CanExecute(null))
        {
            _vm.GoBackCommand.Execute(null);
            e.Handled = true;
        }
    }
}
