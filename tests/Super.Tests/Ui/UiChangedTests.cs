using System.Numerics;
using Rendition;
using Super.Testing;
using Super.Ui;

namespace Super.Tests.Ui;

/// <summary>What counts as a change of the interface for a window that draws on demand: what reaches the screen, not what was described.</summary>
public sealed class UiChangedTests
{
    /// <summary>An interface on screen, and what watches it for changes.</summary>
    private sealed class Watched
    {
        private readonly UiChanges _changes = new() { Watching = true };

        public UiTree Tree { get; } = new();

        public void Update(UiView? view) => Tree.Update(view, 800, 600);

        public bool Changed()
        {
            _changes.Look(Tree);
            return _changes.Take();
        }
    }

    private static Watched Shown(UiView view)
    {
        var watched = new Watched();
        watched.Update(view);
        Assert.True(watched.Changed());
        Assert.False(watched.Changed());
        return watched;
    }

    private static UiView Menu(string title, Action press) => new VStack { new Text(title), new Button("Play", press) };

    [Fact]
    public void An_interface_described_anew_that_looks_the_same_has_not_changed()
    {
        int presses = 0;
        var shown = Shown(Menu("Title", () => presses++));

        // A new closure every time, so the button is a new description and is laid out again.
        shown.Update(Menu("Title", () => presses += 2));

        Assert.False(shown.Changed());
    }

    [Fact]
    public void Another_text_is_a_change_once()
    {
        var shown = Shown(Menu("Title", () => { }));

        shown.Update(Menu("Paused", () => { }));

        Assert.True(shown.Changed());
        Assert.False(shown.Changed());
    }

    [Fact]
    public void Another_colour_and_another_place_are_changes()
    {
        static UiView Box(Color color, float x) => new Rectangle().Fill(color).Frame(20f, 20f).Offset(x, 0f);

        var shown = Shown(Box(Color.White, 0f));

        shown.Update(Box(Color.Black, 0f));
        Assert.True(shown.Changed());

        shown.Update(Box(Color.Black, 1f));
        Assert.True(shown.Changed());
    }

    [Fact]
    public void An_interface_that_goes_away_is_a_change()
    {
        var shown = Shown(new Text("Title"));

        shown.Update(null);

        Assert.True(shown.Changed());
    }

    [Fact]
    public void Another_picture_in_the_same_place_is_a_change_and_the_texture_it_is_bound_to_is_not()
    {
        var content = new Content(new MemoryContent());
        GameImage first = content.UiImages.Image(2, 2, new byte[16]);
        GameImage second = content.UiImages.Image(2, 2, new byte[16]);
        var shown = Shown(new Image(first).Frame(20f, 20f));

        // The renderer writes the texture into the quad before each frame.
        shown.Tree.BindImages(_ => 7);
        shown.Update(new Image(first).Frame(20f, 20f));
        Assert.False(shown.Changed());

        shown.Update(new Image(second).Frame(20f, 20f));
        Assert.True(shown.Changed());
    }

    [Fact]
    public void The_blur_of_the_game_behind_is_a_change()
    {
        var shown = Shown(new BlurModifier(new Text("cover"), 0.5f));

        shown.Update(new BlurModifier(new Text("cover"), 0.6f));

        Assert.True(shown.Changed());
        Assert.False(shown.Changed());
    }

    [Fact]
    public void A_tooltip_that_comes_and_goes_is_a_change()
    {
        var view = new Text("Title");
        var shown = Shown(view);

        shown.Tree.ShowOverlays(null, new Text("tip"), Vector2.Zero);
        Assert.True(shown.Changed());
        shown.Tree.ShowOverlays(null, new Text("tip"), Vector2.Zero);
        Assert.False(shown.Changed());

        shown.Update(view);
        shown.Tree.ShowOverlays(null, null, Vector2.Zero);
        Assert.True(shown.Changed());
    }

    [Fact]
    public void A_change_is_kept_until_it_is_taken_however_many_looks_come_between()
    {
        var changes = new UiChanges { Watching = true };
        var tree = new UiTree();
        tree.Update(new Text("Title"), 800, 600);

        changes.Look(tree);
        changes.Look(tree);

        Assert.True(changes.Take());
        Assert.False(changes.Take());
    }

    [Fact]
    public void Nothing_is_compared_while_nothing_watches()
    {
        var changes = new UiChanges();
        var tree = new UiTree();
        tree.Update(new Text("Title"), 800, 600);

        changes.Look(tree);

        Assert.False(changes.Take());
    }
}
