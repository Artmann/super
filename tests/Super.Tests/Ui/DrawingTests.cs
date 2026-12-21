using System.Numerics;
using Rendition;
using Super.Ui;

namespace Super.Tests.Ui;

public class DrawingTests
{
    private static readonly Color Red = new(1f, 0f, 0f);
    private static readonly Color Blue = new(0f, 0f, 1f);

    private static OverlayQuad[] Show(UiView view)
    {
        var tree = new UiTree();
        tree.Update(view, 800, 600);
        return tree.Quads.ToArray();
    }

    private static UiView Block(float width = 100f, float height = 100f) => new Spacer().Frame(width, height);

    [Fact]
    public void A_box_writes_its_radius_and_border_on_one_quad()
    {
        var quad = Assert.Single(Show(Block().Background(Red).CornerRadius(8f).Border(2f, Blue)));
        Assert.Equal(new Vector4(8f), quad.Radii);
        Assert.Equal(2f, quad.BorderWidth);
        Assert.Equal(new Vector4(0f, 0f, 1f, 1f), quad.BorderColor);
    }

    [Fact]
    public void A_border_draws_with_no_background()
    {
        var quad = Assert.Single(Show(Block().Border(1f, Blue)));
        Assert.Equal(0f, quad.Color.W);
        Assert.Equal(1f, quad.BorderWidth);
    }

    [Fact]
    public void A_corner_radius_clips_what_is_inside()
    {
        var quads = Show(Block().Background(Blue).CornerRadius(8f).Background(Red));
        var inner = Show(Block().Background(Blue).Padding(1f).CornerRadius(8f).Background(Red))[1];
        Assert.Single(quads);
        Assert.Equal(new Vector4(8f), inner.ClipRadii);
        Assert.Equal(new Vector4(349f, 249f, 102f, 102f), inner.Clip);
    }

    [Fact]
    public void A_plain_view_has_no_clip()
    {
        Assert.Equal(default, Assert.Single(Show(Block().Background(Red))).Clip);
    }

    [Fact]
    public void A_clip_ends_with_its_view()
    {
        var quads = Show(new VStack(Spacing: 0f)
        {
            Block().Background(Blue).Padding(1f).CornerRadius(8f),
            Block().Background(Red),
        });
        Assert.NotEqual(default, quads[0].Clip);
        Assert.Equal(default, quads[1].Clip);
    }

    [Fact]
    public void Nested_clips_intersect_and_keep_the_innermost_radius()
    {
        var view = Block(200f, 200f).Background(Blue)
            .Padding(0f).CornerRadius(4f).Frame(100f, 100f, alignment: Alignment.TopLeading)
            .Padding(0f).CornerRadius(10f).Background(Red);
        var inner = Show(view)[1];
        Assert.Equal(new Vector4(4f), inner.ClipRadii);
        Assert.Equal(new Vector4(350f, 250f, 100f, 100f), inner.Clip);
    }

    [Fact]
    public void An_inner_clip_with_no_radius_keeps_the_outer_one()
    {
        var clipped = new ScrollView { Block(100f, 100f).Background(Blue) }.Frame(50f, 50f);
        var inner = Show(clipped.Padding(0f).CornerRadius(10f))[0];
        Assert.Equal(new Vector4(10f), inner.ClipRadii);
    }

    [Fact]
    public void Opacity_multiplies_through_what_is_inside()
    {
        var quads = Show(Block().Background(Blue).Opacity(0.5f).Padding(1f).Background(Red).Opacity(0.5f));
        Assert.Equal(0.5f, quads[0].Color.W);
        Assert.Equal(0.25f, quads[1].Color.W);
    }

    [Fact]
    public void Opacity_reaches_the_border_and_text()
    {
        var quads = Show(new Text("a").Border(1f, Blue).Opacity(0.5f));
        Assert.Equal(0.5f, quads[0].BorderColor.W);
        Assert.Equal(0.5f, quads[1].Color.W);
    }

    [Fact]
    public void Canvas_draws_local_commands_inside_its_scaled_frame()
    {
        var view = new Canvas(draw =>
        {
            Assert.Equal(new UiSize(100f, 80f), draw.Size);
            draw.Line(new Vector2(-5f, 10f), new Vector2(20f, 10f), Red, 4f);
            draw.Rectangle(new UiRect(120f, 0f, 10f, 10f), Red);
            draw.Text("Node", new UiRect(12f, 20f, 56f, 20f));
        }).Frame(100f, 80f).Opacity(0.5f).Scale(0.5f);
        var tree = new UiTree();
        tree.Update(view, 800, 600);
        var quads = tree.Quads.ToArray();

        var line = Assert.Single(quads, quad => quad.Kind == OverlayKind.Segment);
        Assert.Equal(2f, line.Thickness);
        Assert.Equal(0.5f, line.Color.W);
        Assert.Equal(new Vector4(375f, 280f, 50f, 40f), line.Clip);
        Assert.DoesNotContain(quads, quad => quad.Kind == OverlayKind.Box && quad.Color.X == 1f && quad.Color.Y == 0f);
        var text = Assert.Single(tree.ShownText);
        Assert.Equal("Node", text.Text);
        Assert.Equal(381f, text.Frame.X);
    }

    [Fact]
    public void Nothing_outside_a_clip_is_added()
    {
        var content = new VStack(Spacing: 0f)
        {
            Block(100f, 40f).Background(Red),
            Block(100f, 40f).Background(Red),
            Block(100f, 40f).Background(Red),
            Block(100f, 40f).Background(Red),
        };
        var tree = new UiTree();
        tree.Update(new ScrollView { content }.Frame(100f, 60f), 800, 600);

        // Two rows, and the scrollbar's thumb. Its clear track isn't drawn.
        Assert.Equal(3, tree.Quads.Length);
    }

    [Fact]
    public void A_thumb_shorter_than_the_bar_is_thick_rounds_by_half_its_length()
    {
        var content = new VStack(Spacing: 0f);
        for (int i = 0; i < 50; i++)
        {
            content.Add(Block(70f, 40f).Background(Red));
        }

        var theme = Theme.Dark with { Scrollbar = ThemeScrollbar.Default with { Thickness = 24f, MinThumb = 8f, Track = Blue } };
        var tree = new UiTree();
        tree.Update(new ScrollView { content }.Frame(100f, 100f).Theme(theme), 800, 600);

        // 100 of 2000 makes a 5 long thumb, held to 8: its ends round by 4, not by half of the 24 thick track.
        // It keeps 3 in from each side of the bar, so it's 18 wide.
        var thumb = tree.Quads[^1];
        Assert.Equal(new Vector2(18f, 8f), thumb.Size);
        Assert.Equal(new Vector4(4f), thumb.Radii);
        Assert.Equal(new Vector4(12f), tree.Quads[^2].Radii);
    }

    /// <summary>The thumb of a 100 by 100 scroll view over 400 of content, with its bar lit or not.</summary>
    private static OverlayQuad Thumb(Theme theme, bool lit)
    {
        var content = new VStack(Spacing: 0f);
        for (int i = 0; i < 10; i++)
        {
            content.Add(Block(70f, 40f));
        }

        var view = new ScrollView { content }.Frame(100f, 100f).Theme(theme);
        var tree = new UiTree();
        tree.Update(view, 800, 600);
        if (lit)
        {
            ScrollNode(tree.Root!).Scroll.BarLit = true;
            tree.RequestLayout();
            tree.Update(view, 800, 600);
        }

        return tree.Quads[^1];
    }

    private static UiNode ScrollNode(UiNode node) =>
        node.View is ScrollView ? node : node.Children.OfType<UiNode>().Select(ScrollNode).First(found => found is not null);

    [Fact]
    public void A_thumb_is_slimmer_than_its_bar_and_widens_under_the_pointer()
    {
        var resting = Thumb(Theme.Dark, lit: false);
        var lit = Thumb(Theme.Dark, lit: true);

        // The 70 wide content and the 10 wide bar make an 80 wide view in the middle of the 100, from 360 to 440,
        // so the bar runs from 430 to 440. The thumb keeps 3 in from each side of it, and 1.5 while lit.
        Assert.Equal(new Vector2(433f, 250f), resting.Position);
        // 100 of 400 is 25 long, held to the shortest thumb, 28.
        Assert.Equal(new Vector2(4f, 28f), resting.Size);
        Assert.Equal(new Vector2(431.5f, 250f), lit.Position);
        Assert.Equal(7f, lit.Size.X);
        Assert.True(lit.Color.W > resting.Color.W, $"The lit thumb should be stronger than {resting.Color.W}, but is {lit.Color.W}.");
    }

    [Fact]
    public void An_inset_wider_than_the_bar_leaves_a_thumb_one_unit_thick()
    {
        var theme = Theme.Dark with { Scrollbar = ThemeScrollbar.Default with { ThumbInset = 50f } };

        Assert.Equal(1f, Thumb(theme, lit: false).Size.X);
    }

    [Fact]
    public void The_light_theme_draws_a_see_through_dark_thumb_the_dark_theme_a_see_through_pale_one()
    {
        var light = Thumb(Theme.Light, lit: false);
        var dark = Thumb(Theme.Dark, lit: false);

        Assert.Equal(Vector3.Zero, new Vector3(light.Color.X, light.Color.Y, light.Color.Z));
        Assert.Equal(Vector3.One, new Vector3(dark.Color.X, dark.Color.Y, dark.Color.Z));
        Assert.InRange(light.Color.W, 0.05f, 0.95f);
        Assert.InRange(dark.Color.W, 0.05f, 0.95f);
    }

    [Fact]
    public void Text_outside_a_clip_is_not_shown()
    {
        var content = new VStack(Spacing: 0f)
        {
            new Text("seen").Frame(height: 40f),
            new Text("hidden").Frame(height: 40f),
        };
        var tree = new UiTree();
        tree.Update(new ScrollView { content }.Frame(100f, 30f), 800, 600);
        Assert.Contains(tree.ShownText, shown => shown.Text == "seen");
        Assert.DoesNotContain(tree.ShownText, shown => shown.Text == "hidden");
    }

#if DEBUG
    [Fact]
    public void Too_many_quads_throw_in_a_debug_build()
    {
        var stack = new VStack(Spacing: 0f);
        for (int i = 0; i <= OverlayQuad.MaxPerFrame; i++)
        {
            stack.Add(Block(1f, 1f).Background(Red));
        }

        var error = Assert.Throws<InvalidOperationException>(() => Show(stack));
        Assert.Equal(
            "This interface draws more than 8192 quads, and each character of text is one. The rest won't show.",
            error.Message);
    }
#else
    [Fact]
    public void Quads_past_8192_are_dropped_in_a_release_build()
    {
        var stack = new VStack(Spacing: 0f);
        for (int i = 0; i < 8192 + 10; i++)
        {
            stack.Add(Block(1f, 1f).Background(Red));
        }

        Assert.Equal(8192, Show(stack).Length);
    }
#endif
}
