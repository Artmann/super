using Rendition;
using Rendition.Passes;

namespace Super.Tests;

public sealed class LevelPickTests
{
    // A model of scale 1 in a 16-texel face with 1 texel allowed: 16 / 2 / 1 = 8 units of error a unit away.
    private static readonly LevelPick Pick = new([new DetailLevel(300, 100, 0.01f), new DetailLevel(400, 30, 0.05f)], 8f);

    [Theory]
    [InlineData(0.05f, 0)]
    [InlineData(0.08f, 1)]
    [InlineData(0.2f, 1)]
    [InlineData(0.4f, 2)]
    [InlineData(10f, 2)]
    public void Picks_the_simplest_version_whose_error_the_distance_covers(float distance, int expected)
    {
        Assert.Equal(expected, Pick.At(distance));
    }

    [Fact]
    public void A_model_without_simpler_versions_is_always_drawn_whole()
    {
        var pick = new LevelPick([], 0f);

        Assert.Equal(0, pick.At(1000f));
    }
}
