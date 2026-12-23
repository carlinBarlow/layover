namespace Layover.Core.Services;

/// <summary>How a batch of renames went.</summary>
/// <param name="Problems">One line per file that couldn't be renamed ("Heat (1995).mkv: a file with that name already exists").</param>
public sealed record RenameResult(int Renamed, IReadOnlyList<string> Problems);

/// <summary>
/// The Rename helper: suggests names that follow the naming guide and, only when asked, renames the files.
/// Watch history, resume points and previews stay with the title because the library keeps its records and
/// only updates their paths.
/// </summary>
public interface IRenameService
{
    /// <summary>Every movie and episode on a connected drive whose name doesn't follow the guide.</summary>
    Task<IReadOnlyList<RenameSuggestion>> GetSuggestionsAsync(CancellationToken ct = default);

    Task<RenameResult> ApplyAsync(IReadOnlyList<RenameSuggestion> renames, CancellationToken ct = default);
}
