using System.Text;
using Super.Testing;

namespace Super.Tests;

public sealed class NamedColorsTests
{
    [Fact]
    public void A_palette_gives_its_colours_as_written_and_as_light()
    {
        var palette = NamedColors.Parse(Encoding.UTF8.GetBytes("""{ "grass": "#9DBF4E", "black": "#000000" }"""));

        Assert.Equal(["grass", "black"], palette.Names);
        Assert.Equal(Color.Hex("#9DBF4E"), palette.Srgb("grass"));
        // 0x9D is 157 / 255 = 0.6157 as written, which is ((0.6157 + 0.055) / 1.055) ^ 2.4 = 0.3372 as light.
        Assert.Equal(0.3372f, palette.Linear("grass").X, 3);
        Assert.Equal(0f, palette.Linear("black").Y);
    }

    [Fact]
    public void A_name_it_lacks_throws_naming_the_file_and_the_names_it_has()
    {
        var palette = NamedColors.Parse(Encoding.UTF8.GetBytes("""{ "grass": "#9DBF4E" }"""));

        var problem = Assert.Throws<KeyNotFoundException>(() => palette.Srgb("moss"));

        Assert.Contains("palette.json", problem.Message);
        Assert.Contains("\"moss\"", problem.Message);
        Assert.Contains("grass", problem.Message);
    }

    [Theory]
    [InlineData("""[ "#9DBF4E" ]""")]
    [InlineData("""{ "grass": "green" }""")]
    [InlineData("""{ "grass": 7 }""")]
    [InlineData("""{ "grass": """)]
    public void A_file_that_isnt_names_and_hex_colours_throws_naming_it(string json)
    {
        var problem = Assert.Throws<FormatException>(() => NamedColors.Parse(Encoding.UTF8.GetBytes(json)));

        Assert.Contains("palette.json", problem.Message);
    }

    [Fact]
    public void The_game_reads_the_palette_from_its_content()
    {
        var content = new Content(new MemoryContent { ["palette.json"] = """{ "grass": "#9DBF4E" }""" });

        var palette = content.Palette;

        Assert.Equal(Color.Hex("#9DBF4E"), palette.Srgb("grass"));
        Assert.Same(palette, content.Palette);
    }

    [Fact]
    public void Content_without_a_palette_says_so()
    {
        var content = new Content(new MemoryContent());

        var problem = Assert.Throws<ContentException>(() => content.Palette);

        Assert.Contains("palette.json", problem.Message);
    }
}
