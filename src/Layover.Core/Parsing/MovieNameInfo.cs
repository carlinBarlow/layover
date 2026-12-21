namespace Layover.Core.Parsing;

/// <summary>What could be read from a movie folder or file name.</summary>
/// <param name="TmdbId">From a "[tmdbid-123]" tag, which skips searching.</param>
public record MovieNameInfo(string Title, int? Year, int? TmdbId);
