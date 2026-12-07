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
    public void Bringing_an_equal_rebuilt_interface_up_to_date_allocates_nothing()
    {
        var game = new BenchGame();
        var tree = new UiTree();
        UpdateBytes(tree, Frames(20, _ => BenchHud.Rebuilt(game)));

        Assert.Equal(0, UpdateBytes(tree, Frames(50, _ => BenchHud.Rebuilt(game))));
    }
}
