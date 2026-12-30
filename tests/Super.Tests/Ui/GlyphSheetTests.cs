using System.Numerics;
using Rendition;
using Super.Testing;
using Super.Ui;

namespace Super.Tests.Ui;

/// <summary>The one image all characters share, which grows when it's full.</summary>
public sealed class GlyphSheetTests
{
    private const float Huge = 300f;

    /// <summary>The part of the sheet a quad shows, as coverage.</summary>
    private static byte[] Ink(UiTree tree, OverlayQuad quad)
    {
        int size = tree.Atlas.Size;
        var low = quad.UvMin * size;
        var high = quad.UvMax * size;
        var ink = new List<byte>();
        for (int y = (int)MathF.Round(low.Y); y < (int)MathF.Round(high.Y); y++)
        {
            for (int x = (int)MathF.Round(low.X); x < (int)MathF.Round(high.X); x++)
            {
                ink.Add(tree.Atlas.Pixels[(y * size + x) * 4 + 3]);
            }
        }

        return [.. ink];
    }

    private static UiTree Shown(UiView view)
    {
        var tree = new UiTree();
        tree.Update(view, 4000, 4000);
        return tree;
    }

    [Fact]
    public void Text_too_big_for_the_first_sheet_shows_every_character()
    {
        var tree = Shown(new Text("YOU").FontSize(Huge));

        Assert.True(tree.Atlas.Size > UiGlyphSheet.StartSize);
        Assert.Equal(3, tree.Quads.Length);
        foreach (var quad in tree.Quads.ToArray())
        {
            Assert.Contains((byte)255, Ink(tree, quad));
        }
    }

    [Fact]
    public void Small_text_keeps_the_first_size()
    {
        Assert.Equal(UiGlyphSheet.StartSize, Shown(new Text("Small")).Atlas.Size);
    }

    [Fact]
    public void What_is_drawn_before_the_sheet_grows_still_shows_its_own_character()
    {
        var expected = Shown(new Text("A"));
        byte[] letter = Ink(expected, Assert.Single(expected.Quads.ToArray()));
        var tree = Shown(new Text("A"));

        // The tooltip grows the sheet, and the tree under it isn't drawn again.
        tree.ShowOverlays(null, new Text("YOU").FontSize(Huge), Vector2.Zero);

        Assert.True(tree.Atlas.Size > UiGlyphSheet.StartSize);
        Assert.Equal(letter, Ink(tree, tree.Quads[0]));
    }

    [Fact]
    public void An_image_drawn_before_the_sheet_grows_keeps_its_own_part()
    {
        var image = new Content(new MemoryContent()).UiImages.Image(2, 2, new byte[16]);
        var tree = Shown(new VStack { new Image(image), new Text("A") });
        var before = tree.Quads[0];

        tree.ShowOverlays(null, new Text("YOU").FontSize(Huge), Vector2.Zero);

        Assert.True(tree.Atlas.Size > UiGlyphSheet.StartSize);
        Assert.Equal((before.UvMin, before.UvMax), (tree.Quads[0].UvMin, tree.Quads[0].UvMax));
    }

    [Fact]
    public void The_spot_for_plain_rectangles_is_solid_at_every_size()
    {
        var sheet = new UiGlyphSheet();
        while (true)
        {
            var at = UiGlyphSheet.SolidUv * sheet.Size;
            for (int offset = -1; offset <= 0; offset++)
            {
                Assert.Equal(255, sheet.Pixels[(((int)at.Y + offset) * sheet.Size + (int)at.X + offset) * 4 + 3]);
            }

            if (sheet.Size == UiGlyphSheet.MaxSize)
            {
                break;
            }

            Assert.True(sheet.TryReserve(sheet.Size, sheet.Size, out _, out _));
        }
    }

    [Fact]
    public void A_character_that_doesnt_fit_takes_no_room_from_smaller_ones()
    {
        var sheet = new UiGlyphSheet();

        Assert.False(sheet.TryReserve(UiGlyphSheet.MaxSize, 10, out _, out _));
        Assert.Equal(UiGlyphSheet.StartSize, sheet.Size);
        Assert.True(sheet.TryReserve(3000, 3000, out _, out _));
        for (int i = 0; i < 3; i++)
        {
            Assert.False(sheet.TryReserve(3000, 3000, out _, out _));
        }

        Assert.True(sheet.TryReserve(900, 900, out _, out _));
    }
}
