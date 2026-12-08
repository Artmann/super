using Super.Ui;
using Super.UiBench;

namespace Super.Tests.Ui;

/// <summary>
/// Super's own work on a steady frame makes no garbage. The views a game builds are its own, so they're
/// built before the measuring starts.
/// </summary>
public sealed class UiAllocationTests
{
    private static long UpdateBytes(UiTree tree, UiView[] frames)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        foreach (var frame in frames)
        {
            tree.Update(frame, 1280, 720);
        }

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static UiView[] Frames(int count, Func<int, UiView> make) =>
        Enumerable.Range(0, count).Select(make).ToArray();

    [Fact]
    public void Bringing_primitives_up_to_date_with_one_changed_value_allocates_nothing()
    {
        var game = new BenchGame();
        var tree = new UiTree();
        UpdateBytes(tree, Frames(20, i => { game.Health[39] = 50 + i % 10; return BenchHud.Rows(game); }));

        // Two-digit values only, so no new character is drawn into the glyph sheet while measuring.
        var frames = Frames(50, i => { game.Health[39] = 60 + i % 10; return BenchHud.Rows(game); });

        Assert.Equal(0, UpdateBytes(tree, frames));
        Assert.Contains(tree.ShownText, shown => shown.Text == "69");
    }

    [Fact]
    public void Laying_out_again_allocates_nothing()
    {
        var view = BenchHud.Rebuilt(new BenchGame());
        var tree = new UiTree();
        for (int i = 0; i < 20; i++)
        {
            tree.RequestLayout();
            tree.Update(view, 1280, 720);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++)
        {
            tree.RequestLayout();
            tree.Update(view, 1280, 720);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Contains(tree.ShownText, shown => shown.Text == "Wood 0");
    }

    private static UiView Tables(int value)
    {
        var flow = new FlowStack();
        var cells = new Grid(Columns: 3);
        var rows = new Grid();
        for (int i = 0; i < 9; i++)
        {
            flow.Add(new Text($"Tag {i}"));
            cells.Add(new Text($"Cell {i}"));
        }

        for (int i = 0; i < 3; i++)
        {
            rows.Add(new GridRow { new Text($"Name {i}"), new Text($"{value}") });
        }

        rows.Add(new Divider());
        return new VStack { flow.Frame(width: 200f), cells, rows };
    }

    [Fact]
    public void Laying_out_grids_and_a_flow_stack_with_one_changed_value_allocates_nothing()
    {
        var tree = new UiTree();
        UpdateBytes(tree, Frames(20, i => Tables(50 + i % 10)));

        Assert.Equal(0, UpdateBytes(tree, Frames(50, i => Tables(60 + i % 10))));
        Assert.Contains(tree.ShownText, shown => shown.Text == "69");
        Assert.Contains(tree.ShownText, shown => shown.Text == "Tag 8");
    }

    [Fact]
    public void Pairing_children_with_their_new_views_allocates_nothing()
    {
        var game = new BenchGame();
        var tree = new UiTree();
        UpdateBytes(tree, Frames(20, i => { game.Health[39] = 50 + i % 10; return BenchHud.Rows(game); }));
        var frames = Frames(50, i => { game.Health[39] = 60 + i % 10; return BenchHud.Rows(game); });
        var root = tree.Root;

        // Only the pairing, without the layout an update does after it.
        long before = GC.GetAllocatedBytesForCurrentThread();
        foreach (var frame in frames)
        {
            UiLayers.Mount(tree, ref root, frame);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Same(tree.Root, root);
    }

    [Fact]
    public void Checking_selectors_that_did_not_change_allocates_nothing()
    {
        var game = new BenchGame();
        var view = BenchHud.Selecting(game);
        var tree = new UiTree();
        UpdateBytes(tree, Frames(20, _ => view));

        Assert.Equal(0, UpdateBytes(tree, Frames(50, _ => view)));
        Assert.Contains(tree.ShownText, shown => shown.Text == "Wood 0");
    }

    [Fact]
    public void Bringing_an_equal_rebuilt_interface_up_to_date_allocates_nothing()
    {
        var game = new BenchGame();
        var tree = new UiTree();
        UpdateBytes(tree, Frames(20, _ => BenchHud.Rebuilt(game)));

        Assert.Equal(0, UpdateBytes(tree, Frames(50, _ => BenchHud.Rebuilt(game))));
    }
}
