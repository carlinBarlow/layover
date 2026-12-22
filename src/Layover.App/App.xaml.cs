using System.IO;   // WPF projects leave System.IO out of implicit usings
using System.Windows;
using Layover.App.ViewModels;
using Layover.App.Views;
using Layover.Core;
using Layover.Infrastructure;
using Layover.Infrastructure.Data;
using LibVLCSharp.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

namespace Layover.App;

public partial class App : Application
{
    private IHost? _host;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppPaths.EnsureCreated();
        ConfigureLogging();
        HookUnhandledExceptions();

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

            // Show the window straight away, then get the database ready and open Home
            var shell = _host.Services.GetRequiredService<ShellWindow>();
            MainWindow = shell;
            shell.Show();

            await LayoverDatabase.InitializeAsync(_host.Services.GetRequiredService<IDbContextFactory<LayoverDbContext>>());
            await _host.Services.GetRequiredService<ShellViewModel>().StartAsync();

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
        Log.Information("Layover exited with code {ExitCode}", e.ApplicationExitCode);
        Log.CloseAndFlush();
        base.OnExit(e);
    }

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
