using System.Globalization;
using System.Text;
using Layover.Core.Services;

namespace Layover.Core;

/// <summary>
/// Global search (Ctrl+K). Matching ignores case, accents and punctuation, so "amelie" finds "Amélie" and
/// "spiderman" finds "Spider-Man". Better matches come first: the whole title, then the start of the title,
/// then the start of a word, then anywhere. Episodes match on their own title only, so searching a show's name
/// finds the show rather than every one of its episodes.
/// </summary>
public static class LibrarySearch
{
    public sealed record Result(SearchEntry Entry, int Rank);

    /// <summary>The best matches, at most <paramref name="perKind"/> movies, shows and episodes each, best first
    /// within each kind. Empty for a blank query.</summary>
    public static IReadOnlyList<Result> Find(IEnumerable<SearchEntry> entries, string? query, int perKind = 8)
    {
        var q = Normalize(query);
        if (q.Length == 0) return [];
        var qCompact = q.Replace(" ", "");
        var words = q.Split(' ');

        return entries
            .Select(e => new Result(e, Rank(Normalize(e.Title), q, qCompact, words)))
            .Where(r => r.Rank >= 0)
            .GroupBy(r => r.Entry.Kind)
            .OrderBy(g => g.Key)   // movies, shows, episodes
            .SelectMany(g => g
                .OrderBy(r => r.Rank)
                .ThenBy(r => r.Entry.Title.Length)
                .ThenBy(r => r.Entry.Title, StringComparer.CurrentCultureIgnoreCase)
                .Take(perKind))
            .ToList();
    }

    /// <summary>0 whole title, 1 title starts with it, 2 a word starts with it, 3 anywhere (also ignoring spaces),
    /// 4 every word somewhere; -1 no match.</summary>
    internal static int Rank(string title, string q, string qCompact, string[] words)
    {
        if (title.Length == 0) return -1;
        if (title == q) return 0;
        if (title.StartsWith(q, StringComparison.Ordinal)) return 1;
        if (title.Contains(" " + q, StringComparison.Ordinal)) return 2;
        if (title.Contains(q, StringComparison.Ordinal) || title.Replace(" ", "").Contains(qCompact, StringComparison.Ordinal)) return 3;
        if (words.Length > 1 && words.All(w => title.Contains(w, StringComparison.Ordinal))) return 4;
        return -1;
    }

    /// <summary>Lower case, accents removed, punctuation turned into single spaces: "Amélie: Part 2!" gives "amelie part 2".</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var sb = new StringBuilder(text.Length);
        var space = false;
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c))
            {
                if (space && sb.Length > 0) sb.Append(' ');
                sb.Append(char.ToLowerInvariant(c));
                space = false;
            }
            else if (c != '\'' && c != '’')   // "Ocean's" reads as "oceans"
            {
                space = true;
            }
        }
        return sb.ToString();
    }
}
