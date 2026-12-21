namespace Layover.Core.Models;

public class Season
{
    public int Id { get; set; }
    public int SeriesId { get; set; }
    public Series Series { get; set; } = null!;

    /// <summary>0 for Specials.</summary>
    public int SeasonNumber { get; set; }
    public string? Name { get; set; }
    public string? Overview { get; set; }
    public string? PosterPath { get; set; }

    public List<Episode> Episodes { get; set; } = [];
}
