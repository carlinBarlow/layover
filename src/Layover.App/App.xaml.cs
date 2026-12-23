using System.Diagnostics;
using System.IO;   // WPF projects leave System.IO out of implicit usings
using System.Windows;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.App.Services;
using Layover.App.ViewModels;
using Layover.App.Views;
using Layover.Core;
using Layover.Core.Services;
using Layover.Infrastructure;
using Layover.Infrastructure.Data;
using Layover.Infrastructure.Scanning;
using LibVLCSharp.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

namespace Layover.App;

public partial class App : Application
{
    // Per data folder, so a throwaway library (LAYOVER_DATA_DIR) can run beside the real one. A real hash:
    // string.GetHashCode differs between processes, so two launches would never meet.
    private static readonly string InstanceName = "Layover-" + Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(AppPaths.Root.ToUpperInvariant())))[..16];

    /// <summary>
    /// Exists while any copy of Layover runs, whatever its data folder. The installer and uninstaller look for it
    /// (AppMutex in installer\Layover.iss) and ask the user to close Layover first. Keep the two names in step.
    /// </summary>
    private const string RunningMutexName = "Layover.Running";

    private IHost? _host;
    private Mutex? _instance;
    private Mutex? _running;
    private EventWaitHandle? _activateRequest;
    private RegisteredWaitHandle? _activateWait;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!BecomeTheOnlyInstance())
        {
            Shutdown();
            return;
        }
        AppPaths.EnsureCreated();
        ConfigureLogging();
        HookUnhandledExceptions();
        Log.Debug("Startup: logging ready at {Ms} ms", SinceLaunch());

#if DEBUG
        var envFile = DevEnvironment.LoadDotEnv();
        Log.Debug(envFile is null ? "No .env file found" : "Loaded environment from {EnvFile}", envFile);
#endif

        try
        {
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
            {
                ContentRootPath = AppContext.BaseDirectory,
            });
            builder.Logging.ClearProviders();   // Serilog only, no console/debug/event log providers
            builder.Services.AddSerilog();
            builder.Services.AddLayoverInfrastructure();
            builder.Services.AddLayoverApp();
            _host = builder.Build();
            Log.Debug("Startup: services built at {Ms} ms", SinceLaunch());

            // Show the window straight away, then get the database ready and open Home
            var shell = _host.Services.GetRequiredService<ShellWindow>();
            MainWindow = shell;
            shell.Show();
            Log.Debug("Startup: window shown at {Ms} ms", SinceLaunch());

            // Off the UI thread, so the shell can paint meanwhile: EF Core builds its model and compiles queries
            // synchronously (about a second on first run), and Home's first load would pay for that on the UI thread.
            // Reading Home here once warms the compiled query cache, so the real load is quick.
            var services = _host.Services;
            await Task.Run(async () =>
            {
                await LayoverDatabase.InitializeAsync(services.GetRequiredService<IDbContextFactory<LayoverDbContext>>());
                await services.GetRequiredService<ILibraryReader>().GetHomeAsync();
            });
            Log.Debug("Startup: database ready at {Ms} ms", SinceLaunch());
            await _host.Services.GetRequiredService<ShellViewModel>().StartAsync();
            Log.Information("Home shown {Ms} ms after launch", SinceLaunch());

            _host.Services.GetRequiredService<DriveMonitor>().Start();

            // Watch the connected libraries; after any change (a drive, a folder added in Settings, a scan) the
            // watched set is matched up again, which costs one small query when nothing changed
            var watcher = _host.Services.GetRequiredService<LibraryWatcher>();
            _ = watcher.RefreshAsync();
            WeakReferenceMessenger.Default.Register<LibraryWatcher, LibraryChangedMessage>(watcher, static (w, _) => w.RefreshAsync());

            // Seek bar previews, made in the background while plugged in and idle
            _host.Services.GetRequiredService<TrickplayService>().Start();
            _host.Services.GetRequiredService<GamepadService>().Start();
            _host.Services.GetRequiredService<DownloadMonitor>().Start();
#if DEBUG
            FrameRateLog.StartIfRequested();
#endif

            // Load the player's plugins now, so the first Play doesn't wait for them
            var libVlc = _host.Services.GetRequiredService<Lazy<LibVLC>>();
            _ = Task.Run(() =>
            {
                try { _ = libVlc.Value; }
                catch (Exception ex) { Log.Error(ex, "LibVLC failed to load"); }
            });

            Log.Information("Layover started");
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Startup failed");
            MessageBox.Show(
                $"Layover could not start.\n\n{ex.Message}\n\nDetails are in the log folder:\n{AppPaths.Logs}",
                "Layover", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Dispose();
        if (_activateRequest is not null)   // only the instance that owns the mutex sets this up
        {
            _activateWait?.Unregister(null);
            _activateRequest.Dispose();
            _instance?.ReleaseMutex();
            Log.Information("Layover exited with code {ExitCode}", e.ApplicationExitCode);
        }
        _instance?.Dispose();
        _running?.Dispose();
        Log.CloseAndFlush();
        base.OnExit(e);
    }

    /// <summary>Milliseconds since the process started, for the startup timing log lines.</summary>
    internal static long SinceLaunch() => (long)(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;

    // ------------------------------------------------------------------ single instance

    /// <summary>
    /// True for the first copy of the app. A second copy asks the first to come to the front, then returns false
    /// so it can exit (two copies would fight over the database and the scan).
    /// </summary>
    private bool BecomeTheOnlyInstance()
    {
        _instance = new Mutex(initiallyOwned: true, InstanceName, out var first);
        if (!first)
        {
            try
            {
                using var request = EventWaitHandle.OpenExisting(InstanceName + ".Activate");
                AllowSetForegroundWindow(AsfwAny);   // Windows only lets the process the user just started do this
                request.Set();
            }
            catch (WaitHandleCannotBeOpenedException) { }   // the first copy is still starting or just exiting
            return false;
        }

        _running = new Mutex(initiallyOwned: false, RunningMutexName);
        _activateRequest = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + ".Activate");
        _activateWait = ThreadPool.RegisterWaitForSingleObject(_activateRequest,
            (_, _) => Dispatcher.BeginInvoke(BringToFront), null, Timeout.Infinite, executeOnlyOnce: false);
        return true;
    }

    private void BringToFront()
    {
        // The player if one is open (it sits above the main window), else the main window
        var window = Windows.OfType<PlayerWindow>().FirstOrDefault() ?? MainWindow;
        if (window is null) return;
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Show();
        window.Activate();
        Log.Information("Brought to the front by a second launch");
    }

    private const int AsfwAny = -1;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    private static void ConfigureLogging()
    {
        Log.Logger = new LoggerConfiguration()
#if DEBUG
            .MinimumLevel.Debug()
#else
            .MinimumLevel.Information()
#endif
            .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)   // quiet EF Core SQL logging
            .MinimumLevel.Override("System.Net.Http.HttpClient", Serilog.Events.LogEventLevel.Warning)   // 4 lines per image otherwise
            .WriteTo.File(Path.Combine(AppPaths.Logs, "layover-.log"),
                rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14)
            .CreateLogger();
    }

    private void HookUnhandledExceptions()
    {
        // UI thread: log, tell the user, keep running
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error(args.Exception, "Unhandled UI exception");
            MessageBox.Show(args.Exception.Message, "Layover error", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };

        // Background threads: the process is going down, so just make sure it is logged
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log.Fatal(args.ExceptionObject as Exception, "Unhandled exception");
            Log.CloseAndFlush();
        };

        // Fire and forget tasks that failed
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error(args.Exception, "Unobserved task exception");
            args.SetObserved();
        };
    }
}
