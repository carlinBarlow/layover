namespace Layover.Core.Parsing;

/// <summary>Season and episode numbers read from an episode file name.</summary>
/// <param name="EpisodeEnd">Last episode of a multi episode file ("S01E01-E02" gives 2), otherwise null.</param>
public record EpisodeNameInfo(int Season, int Episode, int? EpisodeEnd);
