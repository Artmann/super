using Super.Ui;

namespace Super.Tests.Ui;

/// <summary>A view reads game state through <c>Use</c>, and runs again only when what it read changes.</summary>
public sealed class SelectorTests
{
    private sealed class Colony
    {
        public int Wood { get; set; }

        public int Reads { get; set; }

        public int Bodies { get; set; }

        public bool Swapped { get; set; }

        public bool Short { get; set; }

        public List<int> Units { get; } = [];
    }

    private sealed record UnitLabel(Colony Colony, int Index) : UiView
    {
        public override UiView Body => new Text($"Unit {Use(() => Colony.Units[Index])}");
    }

    private sealed record Shortened(Colony Colony, State<int> Tick) : UiView
    {
        public override UiView Body
        {
            get
            {
                Colony.Bodies++;
                int tick = Tick.Value;
                if (Colony.Short)
                {
                    return new Text($"Short {tick}");
                }

                int wood = Use(() => { Colony.Reads++; return Colony.Wood; });
                return new Text($"Wood {wood}");
            }
        }
    }

    private sealed record WoodLabel(Colony Colony) : UiView
    {
        public override UiView Body
        {
            get
            {
                Colony.Bodies++;
                int wood = Use(() => { Colony.Reads++; return Colony.Wood; });
                return new Text($"Wood {wood}");
            }
        }
    }

    private sealed record WoodList(Colony Colony) : UiView
    {
        public override UiView Body => new Text($"Wood {Use(() => new[] { Colony.Wood })[0]}");
    }

    private sealed record Fragile(Colony Colony) : UiView
    {
        public override UiView Body => new Text($"Wood {Use(Read)}");

        private int Read() => ++Colony.Reads > 1 ? throw new InvalidOperationException("no colony") : Colony.Wood;
    }

    private sealed record Shuffled(Colony Colony, State<int> Tick) : UiView
    {
        public override UiView Body
        {
            get
            {
                int tick = Tick.Value;
                if (Colony.Swapped)
                {
                    Use(() => Colony.Wood);
                    UseState(0);
                }
                else
                {
                    UseState(0);
                    Use(() => Colony.Wood);
                }

                return new Text($"Tick {tick}");
            }
        }
    }

    private sealed record Outside : UiView
    {
        public override UiView Body => new Text("Outside");

        public static int Read() => Use(() => 1);
    }

    private sealed record GoldLabel(State<int> Gold) : UiView
    {
        public override UiView Body => new Text($"Gold {Gold.Value}");
    }

    [Fact]
    public void A_view_shows_the_new_value_when_what_its_selector_reads_changes()
    {
        var colony = new Colony { Wood = 3 };
        var view = new WoodLabel(colony);
        var tree = new UiTree();
        tree.Update(view, 800, 600);

        colony.Wood = 4;
        tree.Update(view, 800, 600);

        Assert.Contains(tree.ShownText, shown => shown.Text == "Wood 4");
    }

    [Fact]
    public void Body_does_not_run_again_while_the_selected_value_stays_the_same()
    {
        var colony = new Colony { Wood = 3 };
        var view = new WoodLabel(colony);
        var tree = new UiTree();
        tree.Update(view, 800, 600);
        tree.Update(view, 800, 600);
        tree.Update(view, 800, 600);

        Assert.Equal(1, colony.Bodies);
        // Once in Body, then once for each later update.
        Assert.Equal(3, colony.Reads);
    }

    [Fact]
    public void Only_the_view_whose_value_changed_runs_again()
    {
        var first = new Colony();
        var second = new Colony();
        var view = new VStack { new WoodLabel(first), new WoodLabel(second) };
        var tree = new UiTree();
        tree.Update(view, 800, 600);

        second.Wood = 9;
        tree.Update(view, 800, 600);

        Assert.Equal(1, first.Bodies);
        Assert.Equal(2, second.Bodies);
    }

    [Fact]
    public void A_view_that_left_the_tree_is_not_asked_again()
    {
        var colony = new Colony();
        var tree = new UiTree();
        tree.Update(new WoodLabel(colony), 800, 600);
        tree.Update(new Text("gone"), 800, 600);
        int reads = colony.Reads;

        tree.Update(new Text("gone"), 800, 600);

        Assert.Equal(reads, colony.Reads);
    }

    [Fact]
    public void A_view_handed_another_object_reads_that_one()
    {
        var first = new Colony { Wood = 1 };
        var second = new Colony { Wood = 2 };
        var tree = new UiTree();
        tree.Update(new WoodLabel(first), 800, 600);
        tree.Update(new WoodLabel(second), 800, 600);
        int reads = first.Reads;

        second.Wood = 5;
        first.Wood = 100;
        tree.Update(new WoodLabel(second), 800, 600);

        Assert.Single(tree.ShownText, shown => shown.Text == "Wood 5");
        // The first colony isn't read once the view holds the second.
        Assert.Equal(reads, first.Reads);
    }

    [Fact]
    public void A_selector_that_makes_a_new_list_each_time_still_shows_the_latest()
    {
        var colony = new Colony { Wood = 3 };
        var view = new WoodList(colony);
        var tree = new UiTree();
        tree.Update(view, 800, 600);

        colony.Wood = 4;
        tree.Update(view, 800, 600);

        Assert.Contains(tree.ShownText, shown => shown.Text == "Wood 4");
    }

    [Fact]
    public void A_selector_that_throws_while_checked_names_its_view()
    {
        var view = new Fragile(new Colony());
        var tree = new UiTree();
        tree.Update(view, 800, 600);

        var thrown = Assert.Throws<InvalidOperationException>(() => tree.Update(view, 800, 600));

        Assert.Equal("A selector in Fragile threw: no colony", thrown.Message);
        Assert.Equal("no colony", Assert.IsType<InvalidOperationException>(thrown.InnerException).Message);
    }

    [Fact]
    public void A_view_removed_together_with_what_it_read_does_not_throw()
    {
        var colony = new Colony();
        colony.Units.AddRange([10, 20, 30]);
        var tree = new UiTree();
        tree.Update(new VStack { new UnitLabel(colony, 0), new UnitLabel(colony, 1), new UnitLabel(colony, 2) }, 800, 600);

        colony.Units.RemoveAt(2);
        tree.Update(new VStack { new UnitLabel(colony, 0), new UnitLabel(colony, 1) }, 800, 600);

        Assert.Equal(["Unit 10", "Unit 20"], tree.ShownText.Select(shown => shown.Text));
    }

    [Fact]
    public void Another_view_can_be_shown_after_a_selector_threw()
    {
        var view = new Fragile(new Colony());
        var tree = new UiTree();
        tree.Update(view, 800, 600);
        Assert.Throws<InvalidOperationException>(() => tree.Update(view, 800, 600));

        tree.Update(new Text("Stopped"), 800, 600);

        Assert.Equal("Stopped", Assert.Single(tree.ShownText).Text);
    }

    [Fact]
    public void A_selector_that_Body_stopped_calling_is_not_asked_again()
    {
        var colony = new Colony { Wood = 3 };
        var tick = new State<int>(0);
        var view = new Shortened(colony, tick);
        var tree = new UiTree();
        tree.Update(view, 800, 600);
        colony.Short = true;
        tick.Value = 1;
        tree.Update(view, 800, 600);
        int reads = colony.Reads;
        int bodies = colony.Bodies;

        colony.Wood = 9;
        tree.Update(view, 800, 600);
        tree.Update(view, 800, 600);

        Assert.Equal(reads, colony.Reads);
        Assert.Equal(bodies, colony.Bodies);
    }

    [Fact]
    public void Calling_Use_in_another_order_says_so()
    {
        var colony = new Colony();
        var tick = new State<int>(0);
        var view = new Shuffled(colony, tick);
        var tree = new UiTree();
        tree.Update(view, 800, 600);

        colony.Swapped = true;
        tick.Value = 1;
        var thrown = Assert.Throws<InvalidOperationException>(() => tree.Update(view, 800, 600));

        Assert.Equal(
            "Shuffled called Use, UseState or UseAnimation in a different order than last time. Call them the same way on every run of Body.",
            thrown.Message);
    }

    [Fact]
    public void Use_outside_Body_says_so()
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => Outside.Read());

        Assert.Equal("Use only works while Body or Build runs.", thrown.Message);
    }

    [Fact]
    public void A_view_runs_again_when_a_state_the_game_owns_changes()
    {
        var gold = new State<int>(1);
        var view = new GoldLabel(gold);
        var tree = new UiTree();
        tree.Update(view, 800, 600);

        gold.Value = 2;
        tree.Update(view, 800, 600);

        Assert.Contains(tree.ShownText, shown => shown.Text == "Gold 2");
    }
}
