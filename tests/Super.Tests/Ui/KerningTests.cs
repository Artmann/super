using Super.Ui;

namespace Super.Tests.Ui;

/// <summary>The space between pairs of characters, which faces read from the font once and keep.</summary>
public sealed class KerningTests
{
    private static float Width(GlyphAtlas atlas, string text) => atlas.Measure(text, TextLook.Default, null).Width;

    // A basic Latin pair, kept in the face's table, and one with a character past it, kept in its dictionary.
    [Theory]
    [InlineData("AV")]
    [InlineData("ÅV")]
    public void A_pair_measures_the_same_after_other_pairs_were_kept(string pair)
    {
        float fresh = Width(new GlyphAtlas(), pair);

        var used = new GlyphAtlas();
        foreach (string other in new[] { "AA", "VV", "VA", "ÅÅ", "VÅ", "To" })
        {
            Width(used, other);
        }

        float again = Width(used, pair);
        Assert.True(float.IsFinite(again) && again > 0f, $"{pair} measured {again} wide");
        Assert.Equal(fresh, again);
        Assert.Equal(fresh, Width(used, pair));
    }
}
