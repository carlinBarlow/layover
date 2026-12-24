using Layover.Core.Services;

namespace Layover.Core.Models;

/// <summary>A title marked Not interested on Browse, so it is never recommended again. Unique per (Kind, TmdbId).</summary>
public class HiddenRecommendation
{
    public int Id { get; set; }
    public BrowseKind Kind { get; set; }
    public int TmdbId { get; set; }
    public DateTime HiddenUtc { get; set; }
}
