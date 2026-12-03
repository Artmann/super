using Super.Ui;

namespace Super.Tests.Ui;

/// <summary>Nodes keep the sizes they measured from one layout to the next, until they or something inside them changes.</summary>
public sealed class RemeasureTests
{
    private sealed class Holder
    {
        public State<string>? State { get; set; }
    }

    // Text it can change on its own, the way a component does when its state is set.
    private sealed record Growing(Holder Holder) : UiView
    {
        public override UiView Body
        {
            get
            {
                var state = UseState("ab");
                Holder.State = state;
                return new Text(state.Value);
            }
        }
    }

    private static float LeftOf(UiTree tree, string text)
    {
        var shown = tree.ShownText.Single(found => found.Text == text);
        return shown.Frame.X;
    }

    private static UiView Row(Holder holder) =>
        new HStack { new VStack { new HStack { new Growing(holder), new Text("after") } }.Padding(4f), new Text("end") };

    [Fact]
    public void Text_that_grows_inside_stacks_pushes_what_follows_it()
    {
        var holder = new Holder();
        var tree = new UiTree();
        tree.Update(Row(holder), 800, 600);
        float after = LeftOf(tree, "after");
        float end = LeftOf(tree, "end");

        holder.State!.Value = "abcdefghijklmnopqrstuvwxyz0123456789";
        tree.Update(Row(holder), 800, 600);

        Assert.True(LeftOf(tree, "after") > after + 50f, $"'after' stayed at {LeftOf(tree, "after")}, from {after}");
        Assert.True(LeftOf(tree, "end") > end + 50f, $"'end' stayed at {LeftOf(tree, "end")}, from {end}");
    }
}
