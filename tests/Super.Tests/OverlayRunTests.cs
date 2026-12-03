using Rendition;
using Rendition.Passes;

namespace Super.Tests;

public class OverlayRunTests
{
    // A quad showing the table's texture at slot, or only the atlas where slot is -1.
    private static OverlayQuad Quad(int slot) => new() { TextureIndex = slot + 1 };

    private static List<OverlayRun> Split(params int[] slots)
    {
        var runs = new List<OverlayRun>();
        OverlayRun.Split(slots.Select(Quad).ToArray(), runs);
        return runs;
    }

    [Fact]
    public void Text_alone_is_one_run_of_the_atlas()
    {
        Assert.Equal([new OverlayRun(0, 3, -1)], Split(-1, -1, -1));
    }

    [Fact]
    public void Text_joins_the_image_beside_it()
    {
        Assert.Equal([new OverlayRun(0, 4, 7)], Split(-1, 7, -1, 7));
    }

    [Fact]
    public void A_different_image_starts_a_new_run_in_order()
    {
        Assert.Equal(
            [new OverlayRun(0, 2, 7), new OverlayRun(2, 3, 9), new OverlayRun(5, 1, 7)],
            Split(7, -1, 9, -1, 9, 7));
    }

    [Fact]
    public void No_quads_make_no_runs()
    {
        Assert.Empty(Split());
    }
}
