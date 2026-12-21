namespace Layover.Core.Parsing;

public static class TitleHelper
{
    private static readonly string[] LeadingArticles = ["The ", "A ", "An "];

    /// <summary>
    /// Sort key for a title: drops a leading "The", "A" or "An" so "The Matrix" sorts under M.
    /// A title that is only an article ("The") is kept as is.
    /// </summary>
    public static string MakeSortTitle(string title)
    {
        var t = title.Trim();
        foreach (var article in LeadingArticles)
        {
            if (t.Length > article.Length && t.StartsWith(article, StringComparison.OrdinalIgnoreCase))
                return t[article.Length..].TrimStart();
        }
        return t;
    }
}
