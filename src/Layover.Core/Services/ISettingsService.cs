using Layover.Core.Settings;

namespace Layover.Core.Services;

public interface ISettingsService
{
    /// <summary>The live settings object. Change its properties, then call <see cref="SaveAsync"/>.</summary>
    AppSettings Current { get; }

    /// <summary>
    /// The TMDB key to use: the one entered in Settings if present, otherwise the
    /// TMDB_API_KEY environment variable (loaded from .env in development). Null when neither is set.
    /// </summary>
    string? TmdbApiKey { get; }

    Task SaveAsync();
}
