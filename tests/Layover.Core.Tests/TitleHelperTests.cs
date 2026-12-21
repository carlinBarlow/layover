using Layover.Core.Parsing;

namespace Layover.Core.Tests;

public class TitleHelperTests
{
    [Theory]
    [InlineData("The Matrix", "Matrix")]
    [InlineData("A Quiet Place", "Quiet Place")]
    [InlineData("An American Tail", "American Tail")]
    [InlineData("the godfather", "godfather")]
    [InlineData("  The Thing  ", "Thing")]
    [InlineData("Inception", "Inception")]
    [InlineData("Theater Camp", "Theater Camp")]   // "The" inside a word is not an article
    [InlineData("Anora", "Anora")]
    [InlineData("Avatar", "Avatar")]
    [InlineData("The", "The")]                     // title that is only an article is kept
    [InlineData("", "")]
    public void MakeSortTitle_strips_leading_article(string title, string expected)
    {
        Assert.Equal(expected, TitleHelper.MakeSortTitle(title));
    }
}
