using Super.Ui;

namespace Super.Tests.Ui;

/// <summary>A part of the interface that fails is swapped for something else, and the rest is drawn as usual.</summary>
public sealed class GuardedTests
{
    private sealed record Fragile(State<bool> Broken) : UiView
    {
        protected override UiView Build() =>
            Broken.Value ? throw new InvalidOperationException("The plug came out.") : new VStack { new Text("Works"), new Text("Fine") };
    }

    private sealed record Deep(State<bool> Broken) : UiView
    {
        protected override UiView Build() => new VStack { new Text("Above"), new HStack { new Fragile(Broken) } };
    }

    private static UiView Page(UiView content, List<string>? noted = null) => new VStack
    {
        new Text("Title"),
        new Guarded(content, error =>
        {
            noted?.Add(error.Message);
            return new Text("Failed: " + error.Message);
        }),
        new Text("Footer"),
    };

    private static string[] Shown(UiTree tree) => [.. tree.ShownText.Select(shown => shown.Text)];

    [Fact]
    public void Content_that_works_is_shown_as_it_is()
    {
        var tree = new UiTree();
        tree.Update(Page(new Fragile(new State<bool>(false))), 800, 600);

        Assert.Equal(["Title", "Works", "Fine", "Footer"], Shown(tree));
    }

    [Fact]
    public void Content_that_fails_the_first_time_is_swapped_and_the_rest_is_shown()
    {
        var noted = new List<string>();
        var tree = new UiTree();
        tree.Update(Page(new Deep(new State<bool>(true)), noted), 800, 600);

        Assert.Equal(["Title", "Failed: The plug came out.", "Footer"], Shown(tree));
        Assert.Equal(["The plug came out."], noted);
    }

    [Fact]
    public void Content_that_fails_after_its_state_changed_is_swapped()
    {
        var broken = new State<bool>(false);
        var page = Page(new Deep(broken));
        var tree = new UiTree();
        tree.Update(page, 800, 600);
        Assert.Equal(["Title", "Above", "Works", "Fine", "Footer"], Shown(tree));

        broken.Value = true;
        tree.Update(page, 800, 600);

        Assert.Equal(["Title", "Failed: The plug came out.", "Footer"], Shown(tree));
    }

    [Fact]
    public void Content_is_tried_again_when_the_view_is_described_anew()
    {
        var broken = new State<bool>(true);
        var tree = new UiTree();
        tree.Update(Page(new Deep(broken)), 800, 600);

        broken.Value = false;
        tree.Update(Page(new Deep(broken)), 800, 600);

        Assert.Equal(["Title", "Above", "Works", "Fine", "Footer"], Shown(tree));
    }

    [Fact]
    public void Without_a_guard_what_a_view_throws_reaches_the_game()
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => new UiTree().Update(new Deep(new State<bool>(true)), 800, 600));

        Assert.Equal("The plug came out.", thrown.Message);
    }

    [Fact]
    public void The_inner_of_two_guards_takes_the_failure()
    {
        var tree = new UiTree();
        tree.Update(Page(new Guarded(new Fragile(new State<bool>(true)), _ => new Text("Inner"))), 800, 600);

        Assert.Equal(["Title", "Inner", "Footer"], Shown(tree));
    }
}
