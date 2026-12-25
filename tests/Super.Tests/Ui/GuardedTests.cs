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
    public void Content_that_failed_stays_failed_and_is_tried_again_under_another_id()
    {
        var broken = new State<bool>(true);
        var noted = new List<string>();
        var tree = new UiTree();
        // The page is described anew each time, as a game does every frame, with a new function each time.
        tree.Update(Page(new Deep(broken), noted), 800, 600);
        broken.Value = false;
        tree.Update(Page(new Deep(broken), noted), 800, 600);
        tree.Update(Page(new Deep(broken), noted), 800, 600);

        Assert.Equal(["Title", "Failed: The plug came out.", "Footer"], Shown(tree));
        Assert.Equal(["The plug came out."], noted);

        tree.Update(new VStack { new Guarded(new Deep(broken), _ => new Text("Failed")).Id("second try") }, 800, 600);

        Assert.Equal(["Above", "Works", "Fine"], Shown(tree));
    }

    private sealed record Reads(State<int> Count, State<bool> Broken) : UiView
    {
        protected override UiView Build() => new VStack { new Text($"Before {Count.Value}"), new Fragile(Broken), new Text($"After {Count.Value}") };
    }

    private sealed record Counter(State<int> Count) : UiView
    {
        protected override UiView Build() => new Text($"Count {Count.Value}");
    }

    [Fact]
    public void What_was_built_of_failed_content_is_let_go()
    {
        var count = new State<int>(1);
        var broken = new State<bool>(false);
        var page = Page(new VStack { new Counter(count), new Reads(count, broken), new Counter(count) });
        var tree = new UiTree();
        tree.Update(page, 800, 600);
        Assert.Equal(3, count.ReaderCount);

        broken.Value = true;
        tree.Update(page, 800, 600);

        Assert.Equal(["Title", "Failed: The plug came out.", "Footer"], Shown(tree));
        Assert.Equal(0, count.ReaderCount);
    }

    private sealed record NoBody : UiView
    {
        public override UiView Body => null!;
    }

    [Fact]
    public void A_body_that_gives_no_view_fails_where_it_is_described()
    {
        var tree = new UiTree();
        tree.Update(Page(new VStack { new NoBody() }), 800, 600);

        Assert.Equal(["Title", "Failed: The Body of NoBody gave no view.", "Footer"], Shown(tree));
    }

    [Fact]
    public void What_is_shown_for_a_failure_is_a_component_of_its_own()
    {
        var details = new State<bool>(false);
        var tree = new UiTree();
        UiView Page() => new Guarded(new Fragile(new State<bool>(true)), error =>
            new Text(details.Value ? $"{(UiBodyHooks.Running is null ? "Outside" : "In")} a body: {error.Message}" : "Failed"));
        tree.Update(Page(), 800, 600);
        Assert.Equal(["Failed"], Shown(tree));

        // It read the state while it ran, so it runs again for it, though the failure is the same one.
        details.Value = true;
        tree.Update(Page(), 800, 600);

        Assert.Equal(["In a body: The plug came out."], Shown(tree));
    }

    [Fact]
    public void What_the_other_view_throws_reaches_the_game()
    {
        var tree = new UiTree();
        var page = new Guarded(new Fragile(new State<bool>(true)), _ => throw new NotSupportedException("No spare."));

        Assert.Equal("No spare.", Assert.Throws<NotSupportedException>(() => tree.Update(page, 800, 600)).Message);
    }

    [Fact]
    public void A_button_shown_for_a_failure_can_be_clicked()
    {
        // The game describes its screen anew every frame, so the function is a new one each time.
        using var run = PointerGame.Show(game => new Guarded(
            new Fragile(new State<bool>(true)),
            error => new Button("Turn it off", () => game.Log.Add(error.Message)).Id("off")));

        run.Input.Click("off");
        run.Ticks(4);

        Assert.Equal(["The plug came out."], run.Game.Log);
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
