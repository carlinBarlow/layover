namespace Layover.Core.Services;

/// <summary>Finds a movie's or show's extras on disk when its page opens (they aren't stored in the database).</summary>
public interface IExtrasService
{
    /// <summary>Sorted extras; empty when there are none or the drive isn't connected.</summary>
    Task<IReadOnlyList<ExtraInfo>> GetExtrasAsync(LibraryItemKind kind, int id, CancellationToken ct = default);
}
