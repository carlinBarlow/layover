using System.Globalization;
using System.Text;

namespace Layover.Infrastructure.Metadata;

/// <summary>Picks the TMDB search result that matches a parsed title and year, or none.</summary>
public static class TmdbMatcher
{
    /// <summary>
    /// With a year: only results released within one year of it count (release dates differ between countries),
    /// preferring an exact title, then the exact year, then TMDB's own ranking. No such result means no match;
    /// a placeholder the user can fix beats a confidently wrong poster.
    /// Without a year: an exact title wins, otherwise TMDB's top result.
    /// </summary>
    public static TmdbSearchResult? PickBest(IReadOnlyList<TmdbSearchResult> results, string title, int? year)
    {
        if (results.Count == 0) return null;
        var wanted = Normalize(title);

        bool TitleMatches(TmdbSearchResult r) =>
            Normalize(r.Title) == wanted || (r.OriginalTitle is { } o && Normalize(o) == wanted);

        if (year is null)
            return results.FirstOrDefault(TitleMatches) ?? results[0];

        // OrderBy is stable, so TMDB's ranking breaks ties
        return results
            .Where(r => r.Year is { } y && Math.Abs(y - year.Value) <= 1)
            .OrderBy(r => TitleMatches(r) ? 0 : 1)
            .ThenBy(r => r.Year == year ? 0 : 1)
            .FirstOrDefault();
    }

    /// <summary>"Star Wars: Episode IV – A New Hope" and "star wars episode iv a new hope" compare equal; "&amp;" counts as "and".</summary>
    public static string Normalize(string title)
    {
        var decomposed = title.Replace("&", " and ").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
