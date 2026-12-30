using Rendition;

namespace Super.Tests;

public class LightShadowTilesTests
{
    // With no material table, looking up any draw's material would throw.
    [Fact]
    public void A_frame_without_tiles_looks_at_no_draw()
    {
        var tiles = new LightShadowTiles(null!, new FrameSwitches(), (null!, new ShadowWorld(), null!));

        tiles.Select([], new DrawItem[3], new DrawBalls(), meshDetailScale: 1f);

        Assert.Equal((0, 0), tiles.Counts);
        Assert.True(tiles.Drawn.IsEmpty);
    }
}
