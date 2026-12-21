using Layover.Core.Parsing;

namespace Layover.Core.Tests;

public class LanguageCodesTests
{
    [Theory]
    [InlineData("en", "en")]
    [InlineData("EN", "en")]
    [InlineData("eng", "en")]
    [InlineData("English", "en")]
    [InlineData("fr", "fr")]
    [InlineData("fra", "fr")]      // ISO 639-2/T
    [InlineData("fre", "fr")]      // ISO 639-2/B
    [InlineData("ger", "de")]
    [InlineData("deu", "de")]
    [InlineData("German", "de")]
    [InlineData("jpn", "ja")]
    [InlineData("jp", "ja")]       // common non standard code
    [InlineData("Japanese", "ja")]
    [InlineData("chi", "zh")]
    [InlineData("pt-BR", "pt")]
    [InlineData("zh_TW", "zh")]
    [InlineData("Spanish", "es")]
    public void Normalizes_to_two_letter_code(string token, string expected)
    {
        Assert.Equal(expected, LanguageCodes.Normalize(token));
    }

    [Theory]
    [InlineData("xx")]
    [InlineData("forced")]
    [InlineData("1080p")]
    [InlineData("")]
    [InlineData(null)]
    public void Unknown_gives_null(string? token)
    {
        Assert.Null(LanguageCodes.Normalize(token));
    }
}
