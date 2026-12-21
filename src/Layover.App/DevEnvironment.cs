using System.IO;   // WPF projects leave System.IO out of implicit usings
using DotNetEnv;

namespace Layover.App;

/// <summary>Development only helpers. Called from Debug builds; the installed app never reads .env.</summary>
internal static class DevEnvironment
{
    /// <summary>
    /// Finds .env by walking up from the build output (bin\Debug\net10.0-windows\win-x64) to the
    /// repo root, and loads it into environment variables. Variables that already exist win.
    /// Returns the file loaded, or null when there is none.
    /// </summary>
    public static string? LoadDotEnv()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, ".env");
            if (!File.Exists(path)) continue;

            Env.NoClobber().Load(path);
            return path;
        }
        return null;
    }
}
