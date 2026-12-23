namespace Layover.Core.Tests;

public class ExtrasTests
{
    [Theory]
    [InlineData("Inception (2010)-trailer", ExtraCategory.Trailer, "Inception (2010)")]
    [InlineData("Inception (2010) - Trailer", ExtraCategory.Trailer, "Inception (2010)")]
    [InlineData("making_of_featurette", ExtraCategory.Featurette, "making_of")]
    [InlineData("Heat-behindthescenes", ExtraCategory.BehindTheScenes, "Heat")]
    [InlineData("Heat-deleted", ExtraCategory.DeletedScene, "Heat")]
    [InlineData("Heat - deletedscene", ExtraCategory.DeletedScene, "Heat")]
    [InlineData("Director-interview", ExtraCategory.Interview, "Director")]
    [InlineData("Bloopers-extra", ExtraCategory.Extra, "Bloopers")]
    public void Suffix_gives_category_and_stem(string name, ExtraCategory category, string stem)
    {
        var result = Extras.FromSuffix(name);
        Assert.NotNull(result);
        Assert.Equal(category, result.Value.Category);
        Assert.Equal(stem, result.Value.Stem);
    }

    [Theory]
    [InlineData("Inception (2010)")]
    [InlineData("Spider-Man (2002)")]
    [InlineData("Spider-Man")]                       // "Man" is not an extras tag
    [InlineData("Thor - Love and Thunder (2022)")]
    [InlineData("The Interview (2014)")]
    [InlineData("Trailer Park Boys S01E01")]
    [InlineData("trailer")]                          // a bare word needs a dash before it
    public void Ordinary_names_are_not_extras(string name)
    {
        Assert.Null(Extras.FromSuffix(name));
        Assert.False(Extras.IsExtraFileName(name + ".mkv"));
    }

    [Fact]
    public void Extra_file_names_are_recognised_with_extension() =>
        Assert.True(Extras.IsExtraFileName("Inception (2010)-trailer.mkv"));

    [Theory]
    [InlineData("Featurettes", ExtraCategory.Featurette)]
    [InlineData("behind the scenes", ExtraCategory.BehindTheScenes)]
    [InlineData("Deleted Scenes", ExtraCategory.DeletedScene)]
    [InlineData("TRAILERS", ExtraCategory.Trailer)]
    [InlineData("Interviews", ExtraCategory.Interview)]
    [InlineData("Extras", ExtraCategory.Extra)]
    public void Folder_names_map_to_categories(string folder, ExtraCategory category) =>
        Assert.Equal(category, Extras.CategoryForFolder(folder));

    [Theory]
    [InlineData("Season 1")]
    [InlineData("Specials")]
    [InlineData("Trailer")]
    public void Other_folders_are_not_extras(string folder) => Assert.Null(Extras.CategoryForFolder(folder));

    [Theory]
    [InlineData("making_of.the.film", "Making of the film")]
    [InlineData("Making Of-featurette", "Making Of")]
    [InlineData("  director  commentary ", "Director commentary")]
    [InlineData("___", "___")]                        // nothing readable left: keep the original
    public void Clean_title_reads_well(string name, string expected) => Assert.Equal(expected, Extras.CleanTitle(name));

    [Fact]
    public void Label_joins_context_and_category()
    {
        Assert.Equal("Trailer", new ExtraInfo("a.mkv", "Trailer", ExtraCategory.Trailer).Label);
        Assert.Equal("Season 2 · Deleted scene", new ExtraInfo("b.mkv", "Cut", ExtraCategory.DeletedScene, "Season 2").Label);
    }

    [Fact]
    public void Sort_puts_title_level_first_then_category_then_title()
    {
        var sorted = Extras.Sort(
        [
            new("1", "Zed", ExtraCategory.Featurette),
            new("2", "Cut", ExtraCategory.DeletedScene, "Season 1"),
            new("3", "Alpha", ExtraCategory.Featurette),
            new("4", "Teaser", ExtraCategory.Trailer),
            new("5", "Gag reel", ExtraCategory.Extra, "Season 1"),
        ]);
        Assert.Equal(["4", "3", "1", "2", "5"], sorted.Select(e => e.FilePath));
    }
}
