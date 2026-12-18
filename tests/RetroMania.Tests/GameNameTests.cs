using RetroMania.Core.Import;

namespace RetroMania.Tests;

public class GameNameTests
{
    [Theory]
    [InlineData("Addams Family, The (USA, Europe)", "The Addams Family", "USA, Europe", null)]
    [InlineData("Baldur's Gate (USA) (Disc 2)", "Baldur's Gate", "USA", 2)]
    [InlineData("Sonic The Hedgehog (Japan, USA) (En)", "Sonic The Hedgehog", "Japan, USA", null)]
    [InlineData("Turrican II (Europe) (Disk 1 of 2)", "Turrican II", "Europe", 1)]
    public void Parses_no_intro_and_redump_names(string raw, string title, string? region, int? disc)
    {
        var n = GameName.Parse(raw);

        Assert.Equal(title, n.Title);
        Assert.Equal(region, n.Region);
        Assert.Equal(disc, n.Disc);
    }

    [Fact]
    public void Parses_tosec_year_and_publisher()
    {
        var n = GameName.Parse("Arabian Nights (1993)(Buzz)(M4)[!]");

        Assert.Equal("Arabian Nights", n.Title);
        Assert.Equal(1993, n.Year);
        Assert.Equal("Buzz", n.Publisher);
    }

    [Theory]
    [InlineData("DuckTales (E) [Hack angrylion (06.09.2009)] (POGOv1)", "DuckTales", "Europe")]
    [InlineData("DuckTales (U) (Beta-1989.05.25) [Hack Evgeny (19.11.2010)] (MUSIC,POGOv2)", "DuckTales", "USA")]
    [InlineData("Super Mario Bros. (JU) [!]", "Super Mario Bros.", "Japan, USA")]
    [InlineData("Tetris (UE) [b1]", "Tetris", "USA, Europe")]
    [InlineData("Sonic (W) [o2]", "Sonic", "World")]
    public void Parses_goodtools_names_with_nested_brackets(string raw, string title, string region)
    {
        var n = GameName.Parse(raw);

        Assert.Equal(title, n.Title);
        Assert.Equal(region, n.Region);
    }

    [Fact]
    public void Sort_title_drops_leading_article()
    {
        Assert.Equal("legend of zelda", GameName.MakeSortTitle("The Legend of Zelda"));
    }
}
