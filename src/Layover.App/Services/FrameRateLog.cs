#if DEBUG
using System.Windows.Media;
using System.Windows.Threading;
using Serilog;

namespace Layover.App.Services;

/// <summary>
/// Development aid: with LAYOVER_FPS=1, logs how many frames the UI thread produced each second. Subscribing to
/// CompositionTarget.Rendering makes WPF render every frame, so anything below the display's rate means the UI
/// thread stalled (slow layout, image decoding on scroll).
/// </summary>
internal static class FrameRateLog
{
    public const string EnvVar = "LAYOVER_FPS";

    public static void StartIfRequested()
    {
        if (Environment.GetEnvironmentVariable(EnvVar) != "1") return;

        var frames = 0;
        CompositionTarget.Rendering += (_, _) => frames++;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            Log.Debug("UI frames in the last second: {Frames}", frames);
            frames = 0;
        };
        timer.Start();
    }
}
#endif
