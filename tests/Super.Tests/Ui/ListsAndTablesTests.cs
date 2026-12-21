using System.Numerics;
using Super.Testing;
using Super.Ui;

namespace Super.Tests.Ui;

public sealed class ListsAndTablesTests
{
    private const float Close = 0.01f;

    private sealed record Unit(string Name, int Health);

    private static readonly Unit Archer = new("archer", 30);
    private static readonly Unit Knight = new("knight", 90);
    private static readonly Unit Mage = new("mage", 20);
    private static readonly Unit Scout = new("scout", 50);

    private static readonly Unit[] Units = [Archer, Knight, Mage, Scout];

    private static UiView Corner(UiView view, float width = 400f, float height = 300f) =>
        view.Frame(width, height).Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading);

    private static Vector2 Middle(UiRect frame) => new(frame.X + frame.Width / 2f, frame.Y + frame.Height / 2f);

    private static UiRect Shown(HeadlessRun<PointerGame> run, string text) => run.ShownText.Single(shown => shown.Text == text).Frame;

    /// <summary>The names on screen, top to bottom.</summary>
    private static string[] Order(HeadlessRun<PointerGame> run) => run.ShownText
        .Where(shown => Units.Any(unit => unit.Name == shown.Text))
        .OrderBy(shown => shown.Frame.Y)
        .Select(shown => shown.Text)
        .ToArray();

    private static void ShiftClick(HeadlessRun<PointerGame> run, object id)
    {
        run.Input.Hold(Key.LeftShift);
        run.Ticks(1);
        run.Input.Click(id);
        run.Ticks(2);
        run.Input.Release(Key.LeftShift);
        run.Ticks(1);
    }

    private static void Click(HeadlessRun<PointerGame> run, object id)
    {
        run.Input.Click(id);
        run.Ticks(2);
    }

    private static string Names(IReadOnlySet<Unit> picked) =>
        string.Join(",", picked.Select(unit => unit.Name).Order());

    private static UiView List(IReadOnlySet<Unit> picked, Action<IReadOnlySet<Unit>> onPick) =>
        Corner(new ListView<Unit>(Units, unit => new Text(unit.Name)) { SelectedItems = picked, OnSelectItems = onPick });

    [Fact]
    public void A_list_that_picks_several_adds_and_removes_a_row_on_each_click()
    {
        IReadOnlySet<Unit> picked = new HashSet<Unit>();
        using var run = PointerGame.Show(_ => List(picked, next => picked = next));

        Click(run, Knight);
        Click(run, Scout);
        Assert.Equal("knight,scout", Names(picked));

        Click(run, Knight);
        Assert.Equal("scout", Names(picked));
    }

    [Fact]
    public void Shift_click_picks_every_row_between_the_last_click_and_this_one()
    {
        IReadOnlySet<Unit> picked = new HashSet<Unit>();
        using var run = PointerGame.Show(_ => List(picked, next => picked = next));

        Click(run, Scout);
        ShiftClick(run, Knight);
        Assert.Equal("knight,mage,scout", Names(picked));

        // The range runs from the same row again, so a second shift click reaches back past it.
        ShiftClick(run, Archer);
        Assert.Equal("archer,knight,mage,scout", Names(picked));
    }

    [Fact]
    public void A_list_that_picks_one_still_replaces_the_pick_on_shift_click()
    {
        Unit? selected = null;
        using var run = PointerGame.Show(_ => Corner(new ListView<Unit>(Units, unit => new Text(unit.Name), selected, unit => selected = unit)));

        Click(run, Archer);
        ShiftClick(run, Mage);

        Assert.Same(Mage, selected);
    }

    [Fact]
    public void Enter_on_a_focused_row_picks_it_in_a_list_that_picks_several()
    {
        IReadOnlySet<Unit> picked = new HashSet<Unit>();
        using var run = PointerGame.Show(_ => List(picked, next => picked = next));

        PointerGame.Press(run, Key.Tab);
        PointerGame.Press(run, Key.Enter);

        Assert.Equal("archer", Names(picked));
    }

    [Fact]
    public void A_search_field_shows_a_clear_button_only_with_text_and_the_button_empties_it()
    {
        string text = "";
        using var run = PointerGame.Show(_ => Corner(new SearchField(text, next => text = next), 300f, 40f));

        Assert.DoesNotContain(run.Elements, element => element.Label == "Clear");

        PointerGame.Click(run, Middle(run.Elements.Single(element => element.Role == UiRole.TextField).Frame));
        run.Input.Type("orc");
        run.Ticks(2);
        Assert.Equal("orc", text);

        var clear = run.Elements.Single(element => element.Label == "Clear");
        Assert.Equal(UiRole.Button, clear.Role);
        PointerGame.Click(run, Middle(clear.Frame));

        Assert.Equal("", text);
        Assert.DoesNotContain(run.Elements, element => element.Label == "Clear");
    }

    [Fact]
    public void A_search_field_shows_its_prompt_until_something_is_typed()
    {
        using var run = PointerGame.Show(_ => Corner(new SearchField("") { Prompt = "Find a unit" }, 300f, 40f));

        Assert.Contains(run.ShownText, shown => shown.Text == "Find a unit");
    }

    private static TableColumn<Unit>[] Columns() =>
    [
        new("Name", unit => new Text(unit.Name)) { SortBy = unit => unit.Name },
        new("Health", unit => new Text($"{unit.Health}")) { SortBy = unit => unit.Health, Width = 80f, Alignment = HorizontalAlignment.Trailing },
    ];

    [Fact]
    public void A_click_on_a_title_sorts_by_it_and_another_turns_the_order_round()
    {
        using var run = PointerGame.Show(_ => Corner(new Table<Unit>(Units, Columns())));
        Assert.Equal(["archer", "knight", "mage", "scout"], Order(run));

        PointerGame.Click(run, Middle(run.Elements.Single(element => element.Label == "Health").Frame));
        Assert.Equal(["mage", "archer", "scout", "knight"], Order(run));
        Assert.Equal("Ascending", run.Elements.Single(element => element.Label == "Health").Value);

        PointerGame.Click(run, Middle(run.Elements.Single(element => element.Label == "Health").Frame));
        Assert.Equal(["knight", "scout", "archer", "mage"], Order(run));
        Assert.Equal("Descending", run.Elements.Single(element => element.Label == "Health").Value);
        Assert.Null(run.Elements.Single(element => element.Label == "Name").Value);
    }

    [Fact]
    public void A_table_with_on_sort_shows_the_sort_it_is_given_and_reports_clicks()
    {
        var sort = new TableSort("Name", Descending: true);
        TableSort? asked = null;
        using var run = PointerGame.Show(_ => Corner(new Table<Unit>(Units, Columns()) { Sort = sort, OnSort = next => asked = next }));
        Assert.Equal(["scout", "mage", "knight", "archer"], Order(run));

        PointerGame.Click(run, Middle(run.Elements.Single(element => element.Label == "Name").Frame));

        Assert.Equal(new TableSort("Name"), asked);
        Assert.Equal(["scout", "mage", "knight", "archer"], Order(run));
    }

    [Fact]
    public void Cells_line_up_under_their_titles_and_a_set_width_is_kept()
    {
        using var run = PointerGame.Show(_ => Corner(new Table<Unit>(Units, Columns())));

        var name = Shown(run, "Name");
        var health = Shown(run, "Health");
        var archer = Shown(run, "archer");
        var knightHealth = Shown(run, "90");

        Assert.Equal(name.X, archer.X, Close);
        // Health sits at the trailing edge of its 80 unit column, so its title and numbers end at the same place.
        Assert.Equal(health.Right, knightHealth.Right, Close);
        Assert.True(health.Right > 380f, $"Health ends at {health.Right}");
        Assert.True(health.Right - name.X > 300f);
    }

    [Fact]
    public void A_table_filtered_into_a_new_list_with_the_same_items_does_not_sort_again()
    {
        // A new sort makes a new array, so getting the same one back means it wasn't sorted again.
        var order = new UiTableOrder<Unit>();
        var sort = new TableSort("Health");
        var first = order.Sorted(Units.ToArray(), Columns(), sort);
        Assert.Equal(["mage", "archer", "scout", "knight"], first.Select(unit => unit.Name));

        Assert.Same(first, order.Sorted(Units.ToArray(), Columns(), sort));
    }

    [Fact]
    public void A_table_sorts_again_when_an_item_of_its_list_is_replaced_in_place()
    {
        var units = new List<Unit>(Units);
        using var run = PointerGame.Show(game => Corner(new Table<Unit>(units, Columns()) { Sort = new TableSort("Health"), RowHeight = 30f + game.Reads }));

        units[1] = new Unit("giant", 5);
        run.Game.Reads++;
        run.Ticks(2);

        // The giant has the least health, so it goes above the mage, the first row before.
        Assert.True(Shown(run, "giant").Y < Shown(run, "mage").Y);
    }

    [Fact]
    public void A_table_sorts_again_when_the_sort_key_of_an_item_it_holds_changes()
    {
        // The same items, in the same list, but the knight's health drops, as a unit's does in a fight.
        var health = Units.ToDictionary(unit => unit, unit => unit.Health);
        TableColumn<Unit>[] columns = [new("Name", unit => new Text(unit.Name)) { SortBy = unit => health[unit] }];
        using var run = PointerGame.Show(game => Corner(new Table<Unit>(Units, columns) { Sort = new TableSort("Name"), RowHeight = 30f + game.Reads }));
        Assert.Equal(["mage", "archer", "scout", "knight"], Order(run));

        health[Knight] = 5;
        run.Game.Reads++;
        run.Ticks(2);

        Assert.Equal(["knight", "mage", "archer", "scout"], Order(run));
    }

    [Fact]
    public void Picking_keeps_the_comparer_of_the_games_set()
    {
        // The game picks by name, so a unit rebuilt with new health is still the one it picked.
        var byName = EqualityComparer<Unit>.Create((a, b) => a?.Name == b?.Name, unit => unit.Name.GetHashCode());
        IReadOnlySet<Unit> picked = new HashSet<Unit>(byName);
        using var run = PointerGame.Show(_ => List(picked, next => picked = next));

        Click(run, Knight);

        Assert.True(picked.Contains(Knight with { Health = 1 }));
    }

    [Fact]
    public void Rows_of_a_list_that_picks_several_say_whether_they_are_picked()
    {
        IReadOnlySet<Unit> picked = new HashSet<Unit>();
        using var run = PointerGame.Show(_ => List(picked, next => picked = next));

        Click(run, Knight);

        var rows = run.Elements.Where(element => element.Role == UiRole.Checkbox).ToArray();
        Assert.Equal(Units.Length, rows.Length);
        Assert.Equal([false, true, false, false], rows.OrderBy(row => row.Frame.Y).Select(row => row.Checked == true));
    }

    [Fact]
    public void The_box_over_the_rows_picks_every_shown_row_and_keeps_picks_not_shown()
    {
        var hidden = new Unit("hidden", 1);
        IReadOnlySet<Unit> picked = new HashSet<Unit> { hidden };
        using var run = PointerGame.Show(_ => Corner(new Table<Unit>(Units, Columns()) { SelectedItems = picked, OnSelectItems = next => picked = next }));

        var all = run.Elements.Single(element => element.Label == "Select all");
        Assert.Equal(false, all.Checked);
        PointerGame.Click(run, Middle(all.Frame));
        Assert.Equal("archer,hidden,knight,mage,scout", Names(picked));
        Assert.Equal(true, run.Elements.Single(element => element.Label == "Select all").Checked);

        PointerGame.Click(run, Middle(run.Elements.Single(element => element.Label == "Select all").Frame));
        Assert.Equal("hidden", Names(picked));
    }

    [Fact]
    public void A_click_on_a_row_picks_it()
    {
        Unit? selected = null;
        using var run = PointerGame.Show(_ => Corner(new Table<Unit>(Units, Columns()) { Selected = selected, OnSelect = unit => selected = unit }));

        PointerGame.Click(run, Middle(Shown(run, "mage")));

        Assert.Same(Mage, selected);
    }

    [Fact]
    public void A_long_table_only_makes_the_rows_near_the_screen()
    {
        var many = Enumerable.Range(0, 10_000).Select(i => new Unit($"unit {i}", i)).ToArray();
        using var run = PointerGame.Show(_ => Corner(new Table<Unit>(many, Columns())));

        int shown = run.ShownText.Count(text => text.Text.StartsWith("unit ", StringComparison.Ordinal));
        Assert.InRange(shown, 5, 40);
        Assert.DoesNotContain(run.ShownText, text => text.Text == "unit 9999");
    }

    [Fact]
    public void A_title_stays_over_its_cells_when_the_rows_scroll_and_the_bar_takes_room()
    {
        var many = Enumerable.Range(0, 100).Select(i => new Unit($"unit {i}", i)).ToArray();
        using var run = PointerGame.Show(_ => Corner(new Table<Unit>(many, Columns())));

        Assert.Equal(Shown(run, "Health").Right, Shown(run, "0").Right, Close);
        Assert.True(Shown(run, "Health").Right < 390f, "The bar should take room at the side of the rows.");
    }

    [Fact]
    public void The_titles_keep_the_height_of_a_control_and_the_rows_start_under_them()
    {
        using var run = PointerGame.Show(_ => Corner(new Table<Unit>(Units, Columns()) { RowHeight = 30f }));

        var title = Shown(run, "Name");
        var first = Shown(run, "archer");
        var second = Shown(run, "knight");

        Assert.True(title.Y < 30f, $"The title is at {title.Y}");
        Assert.Equal(30f, second.Y - first.Y, Close);
        Assert.True(first.Y - title.Y < 50f, $"The first row is {first.Y - title.Y} below the title");
    }
}
