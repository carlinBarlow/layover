namespace Layover.Core.Parsing;

/// <summary>An external subtitle file next to a video.</summary>
/// <param name="Language">Two letter ISO 639-1 code ("en"), or null when the name has no recognisable language.</param>
/// <param name="Forced">Only covers foreign language parts ("Movie.es.forced.srt").</param>
/// <param name="Sdh">Subtitles for the deaf and hard of hearing ("sdh", "cc" or "hi").</param>
public record SubtitleFileInfo(string Path, string? Language, bool Forced, bool Sdh);
