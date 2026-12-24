using System.Globalization;

namespace Layover.Core;

/// <summary>How numbers are shown in the UI. Kept here so the wording is the same everywhere and is unit tested.</summary>
public static class DisplayText
{
    /// <summary>"S01E02", or "S01E02-E03" for a double episode file.</summary>
    public static string EpisodeCode(int season, int episode, int? episodeEnd = null) =>
        episodeEnd is { } end && end > episode
            ? $"S{season:00}E{episode:00}-E{end:00}"
            : $"S{season:00}E{episode:00}";

    /// <summary>"2h 28m", "1h", "48m"; null for an unknown or zero runtime.</summary>
    public static string? Runtime(int? minutes) => minutes switch
    {
        null or <= 0 => null,
        < 60 => $"{minutes}m",
        _ when minutes % 60 == 0 => $"{minutes / 60}h",
        _ => $"{minutes / 60}h {minutes % 60}m",
    };

    /// <summary>"1h 12m left", "5m left", "Less than a minute left".</summary>
    public static string TimeLeft(long positionMs, long durationMs)
    {
        var minutes = (int)Math.Round(Math.Max(0, durationMs - positionMs) / 60_000.0);
        return minutes < 1 ? "Less than a minute left" : $"{Runtime(minutes)} left";
    }

    /// <summary>A playback position: "1:12:34", or "12:34" under an hour.</summary>
    public static string Clock(long ms)
    {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    /// <summary>
    /// Reads a time typed by the user: "1:30" (minutes and seconds), "1:02:03", or "95" (seconds).
    /// False for anything else, including seconds or minutes of 60 or more after the first part.
    /// </summary>
    public static bool TryParseClock(string? text, out long ms)
    {
        ms = 0;
        var parts = (text ?? "").Trim().Split(':');
        if (parts.Length is < 1 or > 3 || parts.Any(p => p.Length == 0 || !p.All(char.IsAsciiDigit) || p.Length > 4)) return false;

        long total = 0;
        for (var i = 0; i < parts.Length; i++)
        {
            var n = long.Parse(parts[i], CultureInfo.InvariantCulture);
            if (i > 0 && n >= 60) return false;
            total = total * 60 + n;
        }
        ms = total * 1000;
        return true;
    }

    /// <summary>"★ 7.3", or null when there is no rating.</summary>
    public static string? Rating(double? rating) =>
        rating is > 0 ? "★ " + rating.Value.ToString("0.0", CultureInfo.InvariantCulture) : null;

    /// <summary>"Specials" for season 0, otherwise "Season 2".</summary>
    public static string SeasonName(int seasonNumber) => seasonNumber == 0 ? "Specials" : $"Season {seasonNumber}";

    /// <summary>Joins the parts that have a value: "2010 · PG · 14m · ★ 7.3".</summary>
    public static string JoinParts(params string?[] parts) =>
        string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    /// <summary>"1.4 GB", "700 MB".</summary>
    public static string FileSize(long bytes) => bytes switch
    {
        >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.InvariantCulture) + " GB",
        >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0", CultureInfo.InvariantCulture) + " MB",
        _ => (bytes / 1024.0).ToString("0", CultureInfo.InvariantCulture) + " KB",
    };

    /// <summary>"today", "1 day ago", "3 weeks ago", "2 years ago": a release's age.</summary>
    public static string Ago(DateTime whenUtc, DateTime? nowUtc = null)
    {
        var days = (int)Math.Floor(((nowUtc ?? DateTime.UtcNow) - whenUtc).TotalDays);
        static string Unit(int n, string unit) => $"{n} {unit}{(n == 1 ? "" : "s")} ago";
        return days switch
        {
            < 1 => "today",
            < 14 => Unit(days, "day"),
            < 60 => Unit(days / 7, "week"),
            < 730 => Unit(days / 30, "month"),
            _ => Unit(days / 365, "year"),
        };
    }
}
