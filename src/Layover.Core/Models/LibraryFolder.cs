namespace Layover.Core.Models;

/// <summary>A folder registered in Settings as a Movies or TV Shows library.</summary>
public class LibraryFolder
{
    public int Id { get; set; }
    public required string Path { get; set; }
    public LibraryKind Kind { get; set; }

    /// <summary>False when the folder (or its drive) could not be found at the last check.</summary>
    public bool IsAvailable { get; set; } = true;
    public DateTime? LastScannedUtc { get; set; }
}
