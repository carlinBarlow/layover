using System.Globalization;

namespace Layover.Core.Parsing;

/// <summary>Turns the many ways a language gets written ("en", "eng", "English", "fre", "pt-BR") into one ISO 639-1 code.</summary>
public static class LanguageCodes
{
    // ISO 639-2/B codes, common in subtitle and MKV track names, that differ from the 639-2/T codes .NET exposes
    private static readonly Dictionary<string, string> BibliographicCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["alb"] = "sq", ["arm"] = "hy", ["baq"] = "eu", ["bur"] = "my", ["chi"] = "zh",
        ["cze"] = "cs", ["dut"] = "nl", ["fre"] = "fr", ["geo"] = "ka", ["ger"] = "de",
        ["gre"] = "el", ["ice"] = "is", ["mac"] = "mk", ["mao"] = "mi", ["may"] = "ms",
        ["per"] = "fa", ["rum"] = "ro", ["slo"] = "sk", ["tib"] = "bo", ["wel"] = "cy",
    };

    // Common non standard country style codes
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["jp"] = "ja", ["cn"] = "zh",
    };

    private static readonly Dictionary<string, string> Lookup = Build();

    /// <summary>Returns the two letter code for <paramref name="token"/>, or null if it is not a known language.</summary>
    public static string? Normalize(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        token = token.Trim();
        if (Lookup.TryGetValue(token, out var code)) return code;

        // Region tagged names such as "pt-BR" or "zh_TW": use the language part
        var dash = token.IndexOfAny(['-', '_']);
        if (dash > 0 && Lookup.TryGetValue(token[..dash], out code)) return code;

        return null;
    }

    private static Dictionary<string, string> Build()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.NeutralCultures))
        {
            if (culture.Name.Length == 0) continue;   // invariant culture
            var two = culture.TwoLetterISOLanguageName;
            map.TryAdd(two, two);
            map.TryAdd(culture.ThreeLetterISOLanguageName, two);
            map.TryAdd(culture.EnglishName, two);
        }
        foreach (var (key, value) in BibliographicCodes) map[key] = value;
        foreach (var (key, value) in Aliases) map.TryAdd(key, value);
        return map;
    }
}
