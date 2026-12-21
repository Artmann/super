using System.Numerics;
using Super.Testing;
using Super.Ui;

namespace Super.Tests.Ui;

public sealed class ScrollAndDragTests
{
    private const float Close = 0.01f;
    private const int RowHeight = 40;

    private static readonly Color Solid = new(0.2f, 0.2f, 0.2f);
    private static readonly Vector2 Away = new(600f, 600f);

    private static HeadlessRun<PointerGame> Run(Func<PointerGame, UiView> screen) => PointerGame.Show(screen);

    private static UiView Corner(UiView view) =>
        view.Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading);

    private static UiView Rows(int count = 10)
    {
        var scroll = new ScrollView();
        for (int i = 0; i < count; i++)
        {
            scroll.Add(new Text($"row {i}").Frame(90f, RowHeight, alignment: Alignment.TopLeading));
        }

        return scroll.Frame(100f, 100f);
    }

    private static float Y(HeadlessRun<PointerGame> run, string text) => run.ShownText.Single(shown => shown.Text == text).Frame.Y;

    private static void MoveTo(HeadlessRun<PointerGame> run, Vector2 at)
    {
        run.Input.MoveMouse(at);
        run.Ticks(1);
    }

    private static void Hold(HeadlessRun<PointerGame> run)
    {
        run.Input.Hold(MouseButton.Left);
        run.Ticks(1);
    }

    private static void Release(HeadlessRun<PointerGame> run)
    {
        run.Input.Release(MouseButton.Left);
        run.Ticks(2);
    }

    private static void DragTo(HeadlessRun<PointerGame> run, Vector2 from, Vector2 to)
    {
        MoveTo(run, from);
        Hold(run);
        MoveTo(run, to);
    }

    [Fact]
    public void The_wheel_scrolls_what_it_is_over()
    {
        using var run = Run(_ => Corner(Rows()));
        MoveTo(run, new Vector2(40f, 40f));

        run.Input.Scroll(-1f);
        run.Ticks(1);

        Assert.Equal(32f, Y(run, "row 2"), Close);
    }

    [Fact]
    public void A_wheel_step_sets_how_far_a_notch_scrolls()
    {
        using var run = Run(_ => Corner(Rows().WheelStep(12f)));
        MoveTo(run, new Vector2(40f, 40f));

        run.Input.Scroll(-1f);
        run.Ticks(1);

        Assert.Equal(-12f, Y(run, "row 0"), Close);
    }

    [Fact]
    public void A_theme_set_inside_a_wheel_step_keeps_the_step()
    {
        var thick = Theme.Dark with { Scrollbar = ThemeScrollbar.Default with { Thickness = 30f } };
        using var run = Run(_ => Corner(Rows().Theme(thick).Disabled(false).ControlSize(ControlSize.Small)).WheelStep(12f));
        MoveTo(run, new Vector2(40f, 40f));

        run.Input.Scroll(-1f);
        run.Ticks(1);

        Assert.Equal(-12f, Y(run, "row 0"), Close);
    }

    [Fact]
    public void A_wheel_step_further_in_wins()
    {
        using var run = Run(_ => Corner(Rows().WheelStep(12f)).WheelStep(30f));
        MoveTo(run, new Vector2(40f, 40f));

        run.Input.Scroll(-1f);
        run.Ticks(1);

        Assert.Equal(-12f, Y(run, "row 0"), Close);
    }

    [Fact]
    public void A_wheel_step_below_nothing_scrolls_nothing()
    {
        using var run = Run(_ => Corner(Rows().WheelStep(-12f)));
        MoveTo(run, new Vector2(40f, 40f));

        // Without the limit, turning the wheel up would scroll down.
        run.Input.Scroll(1f);
        run.Ticks(1);

        Assert.Equal(0f, Y(run, "row 0"), Close);
    }

    [Fact]
    public void The_wheel_stops_at_the_ends()
    {
        using var run = Run(_ => Corner(Rows()));
        MoveTo(run, new Vector2(40f, 40f));

        run.Input.Scroll(1f);
        run.Ticks(1);
        Assert.Equal(0f, Y(run, "row 0"), Close);

        run.Input.Scroll(-100f);
        run.Ticks(1);
        Assert.Equal(60f, Y(run, "row 9"), Close);
    }

    [Fact]
    public void The_wheel_moves_outward_once_the_inner_area_can_go_no_further()
    {
        using var run = Run(_ =>
        {
            var outer = new ScrollView { Rows(3) };
            for (int i = 0; i < 5; i++)
            {
                outer.Add(new Text($"outer {i}").Frame(80f, RowHeight));
            }

            return Corner(outer.Frame(120f, 200f));
        });

        MoveTo(run, new Vector2(40f, 40f));
        float before = Y(run, "outer 0");

        // The inner list has 20 pixels to give, so this reaches the outer one on the next notch.
        run.Input.Scroll(-1f);
        run.Ticks(1);
        Assert.Equal(before, Y(run, "outer 0"), Close);

        run.Input.Scroll(-1f);
        run.Ticks(1);
        Assert.Equal(before - 48f, Y(run, "outer 0"), Close);
    }

    [Fact]
    public void The_thumb_follows_the_mouse_anywhere_until_release()
    {
        using var run = Run(_ => Corner(Rows()));

        DragTo(run, new Vector2(95f, 10f), new Vector2(300f, 46f));
        Assert.Equal(10f, Y(run, "row 4"), Close);

        Release(run);
        MoveTo(run, new Vector2(95f, 10f));
        Assert.Equal(10f, Y(run, "row 4"), Close);
    }

    [Fact]
    public void A_press_on_the_track_jumps_there()
    {
        using var run = Run(_ => Corner(Rows()));

        MoveTo(run, new Vector2(95f, 80f));
        Hold(run);

        Assert.Equal(85f, Y(run, "row 9"), Close);
    }

    [Fact]
    public void A_theme_with_a_thicker_bar_takes_presses_across_its_width()
    {
        var thick = Theme.Dark with { Scrollbar = ThemeScrollbar.Default with { Thickness = 30f } };
        using var run = Run(_ => Corner(Rows().Theme(thick)));

        // 75 is on a 30 wide bar at the right of 100, and on the content beside a 10 wide one.
        MoveTo(run, new Vector2(75f, 80f));
        Hold(run);

        Assert.Equal(85f, Y(run, "row 9"), Close);
    }

    [Fact]
    public void A_bar_thicker_than_half_the_view_leaves_the_other_half_to_the_content()
    {
        var thick = Theme.Dark with { Scrollbar = ThemeScrollbar.Default with { Thickness = 80f } };
        using var run = Run(_ => Corner(Rows().Theme(thick)));

        // The bar is held to the right 50 of 100, so a press at 40 is on the rows and one at 60 is on the bar.
        MoveTo(run, new Vector2(40f, 80f));
        Hold(run);
        Release(run);
        Assert.Equal(0f, Y(run, "row 0"), Close);

        MoveTo(run, new Vector2(60f, 80f));
        Hold(run);
        Assert.Equal(85f, Y(run, "row 9"), Close);
    }

    [Fact]
    public void A_bar_thinner_than_nothing_takes_no_room()
    {
        var negative = Theme.Dark with { Scrollbar = ThemeScrollbar.Default with { Thickness = -10f } };
        var scroll = new ScrollView();
        for (int i = 0; i < 10; i++)
        {
            scroll.Add(new Text($"row {i}").Frame(maxWidth: UiExtensions.Infinity, minHeight: RowHeight, alignment: Alignment.TopTrailing));
        }

        using var run = Run(_ => Corner(scroll.Frame(100f, 100f).Theme(negative)));
        var row = run.ShownText.Single(shown => shown.Text == "row 0").Frame;

        Assert.Equal(100f, row.X + row.Width, 0.5f);
    }

    [Fact]
    public void Scrolling_keeps_hover_on_what_is_under_the_cursor_now()
    {
        using var run = Run(_ =>
        {
            var scroll = new ScrollView();
            for (int i = 0; i < 10; i++)
            {
                int row = i;
                scroll.Add(new Pressable(look => new Text(look.Hovered ? $"over {row}" : $"row {row}").Frame(80f, RowHeight).Background(Solid)).Id(row));
            }

            return Corner(scroll.Frame(100f, 100f));
        });
        MoveTo(run, new Vector2(40f, 10f));
        Assert.Contains(run.ShownText, shown => shown.Text == "over 0");

        run.Input.Scroll(-1f);
        run.Ticks(1);

        Assert.Contains(run.ShownText, shown => shown.Text == "over 1");
        Assert.DoesNotContain(run.ShownText, shown => shown.Text == "over 0");
    }

    private static UiView RowsAt(float? offset, int count = 10)
    {
        var scroll = new ScrollView(Offset: offset);
        for (int i = 0; i < count; i++)
        {
            scroll.Add(new Text($"row {i}").Frame(90f, RowHeight, alignment: Alignment.TopLeading));
        }

        return scroll.Frame(100f, 100f);
    }

    [Fact]
    public void A_scroll_view_appears_at_its_offset()
    {
        using var run = Run(_ => Corner(RowsAt(80f)));

        Assert.Equal(0f, Y(run, "row 2"), Close);
    }

    [Fact]
    public void An_offset_past_the_end_stops_at_the_end()
    {
        using var run = Run(_ => Corner(RowsAt(10000f)));

        Assert.Equal(60f, Y(run, "row 9"), Close);
    }

    [Fact]
    public void The_wheel_moves_a_scroll_view_away_from_its_offset()
    {
        using var run = Run(_ => Corner(RowsAt(80f)));
        MoveTo(run, new Vector2(40f, 40f));

        run.Input.Scroll(-1f);
        run.Ticks(2);

        Assert.Equal(32f, Y(run, "row 4"), Close);
    }

    [Fact]
    public void A_changed_offset_moves_a_scroll_view_again()
    {
        using var run = Run(game => Corner(RowsAt(game.Reads > 0 ? 120f : 80f)));
        MoveTo(run, new Vector2(40f, 40f));
        run.Input.Scroll(-1f);
        run.Ticks(1);

        run.Game.Reads = 1;
        run.Ticks(1);

        Assert.Equal(0f, Y(run, "row 3"), Close);
    }

    [Fact]
    public void An_offset_the_content_is_too_short_for_is_reached_when_the_content_grows()
    {
        using var run = Run(game => Corner(RowsAt(80f, game.Reads > 0 ? 10 : 3)));
        Assert.Equal(20f, Y(run, "row 1"), Close);

        run.Game.Reads = 1;
        run.Ticks(1);

        Assert.Equal(0f, Y(run, "row 2"), Close);
    }

    [Fact]
    public void A_scroll_view_moved_by_hand_stays_put_when_the_content_grows()
    {
        using var run = Run(game => Corner(RowsAt(80f, game.Reads > 0 ? 10 : 3)));
        MoveTo(run, new Vector2(40f, 40f));
        run.Input.Scroll(1f);
        run.Ticks(1);

        run.Game.Reads = 1;
        run.Ticks(1);

        Assert.Equal(0f, Y(run, "row 0"), Close);
    }

    [Fact]
    public void An_offset_that_is_not_a_number_is_left_out()
    {
        using var run = Run(_ => Corner(RowsAt(float.NaN)));

        Assert.Equal(0f, Y(run, "row 0"), Close);
    }

    [Fact]
    public void Content_that_shrinks_pulls_the_scroll_back()
    {
        using var run = Run(game => Corner(Rows(game.Reads > 0 ? 3 : 10)));
        MoveTo(run, new Vector2(40f, 40f));
        run.Input.Scroll(-100f);
        run.Ticks(1);

        run.Game.Reads = 1;
        run.Ticks(1);

        Assert.Equal(60f, Y(run, "row 2"), Close);
    }

    [Fact]
    public void A_list_selects_what_is_clicked()
    {
        string? selected = null;
        string[] items = ["iron", "wood", "stone"];
        using var run = Run(_ => Corner(new ListView<string>(items, item => new Text(item), selected, item => selected = item).Frame(200f, 200f)));

        var row = run.ShownText.Single(shown => shown.Text == "wood").Frame;
        run.Input.Click(MouseButton.Left, new Vector2(row.X + 2f, row.Y + 2f));
        run.Ticks(2);

        Assert.Equal("wood", selected);
    }

    [Fact]
    public void A_grid_fills_equal_cells_and_skips_empty_ones()
    {
        var tree = new UiTree();
        tree.Update(
            Corner(new Grid(3, ColumnGap: 10f, RowGap: 4f)
            {
                new Text("a"),
                (UiView?)null,
                new Text("c"),
                new Text("d").Frame(height: 50f),
            }.Frame(width: 320f)),
            800,
            600);

        var a = tree.ShownText.Single(shown => shown.Text == "a").Frame;
        var c = tree.ShownText.Single(shown => shown.Text == "c").Frame;
        var d = tree.ShownText.Single(shown => shown.Text == "d").Frame;

        Assert.Equal(220f, c.X - a.X, Close);
        Assert.True(d.Y > a.Bottom + 3f);
    }

    private sealed record Item(string Name);

    private static UiView Slots(PointerGame game, Func<Item, bool>? canDrop = null) => Corner(new HStack(Spacing: 0f)
    {
        new Text("source").Frame(100f, 100f).Background(Solid).Draggable(new Item("gem"), new Text("preview")),
        new Pressable(look => new Text(look.Hovered ? "target over" : "target").Frame(100f, 100f).Background(Solid))
            .DropTarget<Item>(item => game.Log.Add(item.Name), canDrop),
    });

    [Fact]
    public void A_drag_carries_its_payload_to_a_target()
    {
        using var run = Run(game => Slots(game));

        DragTo(run, new Vector2(50f, 50f), new Vector2(150f, 50f));
        Assert.Contains(run.ShownText, shown => shown.Text == "preview");
        Assert.Contains(run.ShownText, shown => shown.Text == "target over");

        Release(run);

        Assert.Equal(["gem"], run.Game.Log);
        Assert.DoesNotContain(run.ShownText, shown => shown.Text == "preview");
    }

    private static UiView Grabbing(PointerGame game, Func<DragStart, Item?> grab) => Corner(new HStack(Spacing: 0f)
    {
        new Text("source").Frame(100f, 100f).Background(Solid).Draggable(grab, item => new Text($"carrying {item.Name}")),
        new Text("target").Frame(100f, 100f).Background(Solid).DropTarget<Item>(item => game.Log.Add(item.Name)),
    });

    private static void DragWith(HeadlessRun<PointerGame> run, MouseButton button, Vector2 from, Vector2 to)
    {
        MoveTo(run, from);
        run.Input.Hold(button);
        run.Ticks(1);
        MoveTo(run, to);
        run.Input.Release(button);
        run.Ticks(2);
    }

    [Fact]
    public void A_middle_drag_carries_what_the_grab_chose_for_it()
    {
        using var run = Run(game => Grabbing(game, start => new Item(start.Button == MouseButton.Middle ? "half" : "all")));

        MoveTo(run, new Vector2(50f, 50f));
        run.Input.Hold(MouseButton.Middle);
        run.Ticks(1);
        MoveTo(run, new Vector2(150f, 50f));
        Assert.Contains(run.ShownText, shown => shown.Text == "carrying half");

        run.Input.Release(MouseButton.Middle);
        run.Ticks(2);

        Assert.Equal(["half"], run.Game.Log);
    }

    [Fact]
    public void Shift_at_the_press_is_seen_by_the_grab()
    {
        using var run = Run(game => Grabbing(game, start => new Item(start.Shift ? "one" : "all")));

        run.Input.Hold(Key.LeftShift);
        DragWith(run, MouseButton.Left, new Vector2(50f, 50f), new Vector2(150f, 50f));
        run.Input.Release(Key.LeftShift);
        run.Ticks(1);
        DragWith(run, MouseButton.Left, new Vector2(50f, 50f), new Vector2(150f, 50f));

        Assert.Equal(["one", "all"], run.Game.Log);
    }

    [Fact]
    public void Cmd_at_the_press_counts_as_control_on_a_mac_only()
    {
        using var run = Run(game => Grabbing(game, start => new Item(start.Control ? "one" : "all")));

        run.Input.Hold(Key.LeftSuper);
        DragWith(run, MouseButton.Left, new Vector2(50f, 50f), new Vector2(150f, 50f));
        run.Input.Release(Key.LeftSuper);

        Assert.Equal([OperatingSystem.IsMacOS() ? "one" : "all"], run.Game.Log);
    }

    [Fact]
    public void A_grab_that_returns_null_does_not_drag()
    {
        using var run = Run(game => Grabbing(game, start => start.Button == MouseButton.Left ? new Item("gem") : null));

        DragWith(run, MouseButton.Right, new Vector2(50f, 50f), new Vector2(150f, 50f));

        Assert.Empty(run.Game.Log);
    }

    [Fact]
    public void A_drag_ends_only_with_the_button_that_began_it()
    {
        using var run = Run(game => Grabbing(game, start => new Item(start.Button.ToString())));

        MoveTo(run, new Vector2(50f, 50f));
        run.Input.Hold(MouseButton.Middle);
        run.Ticks(1);
        MoveTo(run, new Vector2(150f, 50f));
        run.Input.Hold(MouseButton.Left);
        run.Ticks(1);
        run.Input.Release(MouseButton.Left);
        run.Ticks(2);
        Assert.Empty(run.Game.Log);

        run.Input.Release(MouseButton.Middle);
        run.Ticks(2);
        Assert.Equal(["Middle"], run.Game.Log);
    }

    [Fact]
    public void A_right_drag_keeps_a_left_click_held_on_something_else()
    {
        using var run = Run(game => Corner(new HStack(Spacing: 0f)
        {
            new Text("button").Frame(100f, 100f).Background(Solid).OnClick(() => game.Log.Add("click")),
            new Text("source").Frame(100f, 100f).Background(Solid)
                .Draggable(start => start.Button == MouseButton.Right ? new Item("gem") : null, item => new Text("carrying")),
        }));

        MoveTo(run, new Vector2(50f, 50f));
        run.Input.Hold(MouseButton.Left);
        run.Ticks(1);
        MoveTo(run, new Vector2(150f, 50f));
        run.Input.Hold(MouseButton.Right);
        run.Ticks(1);
        MoveTo(run, new Vector2(150f, 150f));
        Assert.Contains(run.ShownText, shown => shown.Text == "carrying");
        run.Input.Release(MouseButton.Right);
        run.Ticks(2);
        MoveTo(run, new Vector2(50f, 50f));
        run.Input.Release(MouseButton.Left);
        run.Ticks(2);

        Assert.Equal(["click"], run.Game.Log);
    }

    [Fact]
    public void A_payload_drag_ignores_the_middle_button()
    {
        using var run = Run(game => Slots(game));

        DragWith(run, MouseButton.Middle, new Vector2(50f, 50f), new Vector2(150f, 50f));

        Assert.Empty(run.Game.Log);
    }

    [Fact]
    public void A_short_wiggle_is_not_a_drag()
    {
        using var run = Run(game => Corner(new Text("x").Frame(100f, 100f).Background(Solid)
            .OnClick(() => game.Log.Add("click"))
            .Draggable(new Item("gem"), new Text("preview"))));

        DragTo(run, new Vector2(50f, 50f), new Vector2(52f, 51f));
        Assert.DoesNotContain(run.ShownText, shown => shown.Text == "preview");

        Release(run);

        Assert.Equal(["click"], run.Game.Log);
    }

    [Fact]
    public void A_drag_that_starts_ends_the_click()
    {
        using var run = Run(game => Corner(new Text("x").Frame(100f, 100f).Background(Solid)
            .OnClick(() => game.Log.Add("click"))
            .Draggable(new Item("gem"))));

        DragTo(run, new Vector2(50f, 50f), new Vector2(70f, 50f));
        Release(run);

        Assert.Empty(run.Game.Log);
    }

    [Fact]
    public void A_refused_target_looks_like_nothing_and_takes_nothing()
    {
        using var run = Run(game => Slots(game, _ => false));

        DragTo(run, new Vector2(50f, 50f), new Vector2(150f, 50f));
        Assert.DoesNotContain(run.ShownText, shown => shown.Text == "target over");

        Release(run);

        Assert.Empty(run.Game.Log);
    }

    [Fact]
    public void Releasing_elsewhere_cancels()
    {
        using var run = Run(game => Slots(game));

        DragTo(run, new Vector2(50f, 50f), Away);
        Release(run);

        Assert.Empty(run.Game.Log);
    }

    [Fact]
    public void A_drag_ends_when_its_source_goes_away()
    {
        using var run = Run(game => game.Reads > 0 ? new Text("gone") : Slots(game));

        DragTo(run, new Vector2(50f, 50f), new Vector2(150f, 50f));
        run.Game.Reads = 1;
        run.Ticks(1);

        Assert.DoesNotContain(run.ShownText, shown => shown.Text == "preview");
    }

    public enum Interruption
    {
        RightButton,
        Key,
        Wheel,
    }

    private static UiView Cancelling(PointerGame game) => Corner(new HStack(Spacing: 0f)
    {
        new Text("source").Frame(100f, 100f).Background(Solid)
            .Draggable(start => new Item("gem"), item => new Text("preview"), cancelOnInput: true),
        new Text("target").Frame(100f, 100f).Background(Solid).DropTarget<Item>(item => game.Log.Add(item.Name)),
    });

    private static void Interrupt(HeadlessRun<PointerGame> run, Interruption interruption)
    {
        if (interruption == Interruption.Wheel)
        {
            run.Input.Scroll(1f);
            run.Ticks(1);
            return;
        }

        if (interruption == Interruption.RightButton)
        {
            run.Input.Hold(MouseButton.Right);
            run.Ticks(1);
            run.Input.Release(MouseButton.Right);
        }
        else
        {
            run.Input.Hold(Key.A);
            run.Ticks(1);
            run.Input.Release(Key.A);
        }

        run.Ticks(1);
    }

    [Theory]
    [InlineData(Interruption.RightButton)]
    [InlineData(Interruption.Key)]
    [InlineData(Interruption.Wheel)]
    public void A_drag_with_cancel_on_input_drops_nothing_after_another_input(Interruption interruption)
    {
        using var run = Run(Cancelling);
        DragTo(run, new Vector2(50f, 50f), new Vector2(150f, 50f));

        Interrupt(run, interruption);
        Release(run);

        Assert.Empty(run.Game.Log);
    }

    [Fact]
    public void Escape_during_a_cancelling_drag_drops_nothing_and_the_game_does_not_see_it()
    {
        using var run = Run(Cancelling);
        run.Game.Watch = input => input.Pressed(Key.Escape);
        DragTo(run, new Vector2(50f, 50f), new Vector2(150f, 50f));
        Assert.Contains(run.ShownText, shown => shown.Text == "preview");

        PointerGame.Press(run, Key.Escape);
        Release(run);

        Assert.Empty(run.Game.Log);
        Assert.Equal(0, run.Game.Reads);
    }

    [Fact]
    public void A_new_drag_after_a_cancelled_one_drops_again()
    {
        using var run = Run(Cancelling);
        DragTo(run, new Vector2(50f, 50f), new Vector2(150f, 50f));
        Interrupt(run, Interruption.RightButton);
        Release(run);
        Assert.Empty(run.Game.Log);

        DragTo(run, new Vector2(50f, 50f), new Vector2(150f, 50f));
        Release(run);

        Assert.Equal(["gem"], run.Game.Log);
    }

    [Fact]
    public void A_key_pressed_after_the_drop_in_the_same_tick_does_not_undo_it()
    {
        using var run = Run(Cancelling);
        DragTo(run, new Vector2(50f, 50f), new Vector2(150f, 50f));

        run.Input.Release(MouseButton.Left);
        run.Input.Press(Key.A);
        run.Ticks(2);

        Assert.Equal(["gem"], run.Game.Log);
    }

    [Fact]
    public void Escape_in_the_tick_a_drag_starts_moving_cancels_it()
    {
        using var run = Run(Cancelling);
        run.Game.Watch = input => input.Pressed(Key.Escape);
        MoveTo(run, new Vector2(50f, 50f));

        run.Input.Hold(MouseButton.Left);
        run.Input.MoveMouse(new Vector2(150f, 50f));
        run.Input.Press(Key.Escape);
        run.Ticks(2);
        Release(run);

        Assert.Empty(run.Game.Log);
        Assert.Equal(0, run.Game.Reads);
    }

    [Fact]
    public void A_sideways_scroll_does_not_cancel_a_drag()
    {
        using var run = Run(Cancelling);
        DragTo(run, new Vector2(50f, 50f), new Vector2(150f, 50f));

        run.Input.Scroll(0f);
        run.Ticks(1);
        Release(run);

        Assert.Equal(["gem"], run.Game.Log);
    }

    [Theory]
    [InlineData(Interruption.RightButton)]
    [InlineData(Interruption.Key)]
    [InlineData(Interruption.Wheel)]
    public void Another_input_before_the_drag_moves_leaves_the_click(Interruption interruption)
    {
        using var run = Run(game => Corner(new Pressable(_ => new Text("source").Frame(100f, 100f).Background(Solid), () => game.Log.Add("clicked"))
            .Draggable(start => start.Button == MouseButton.Left ? new Item("gem") : null, item => new Text("preview"), cancelOnInput: true)));
        MoveTo(run, new Vector2(50f, 50f));
        Hold(run);

        Interrupt(run, interruption);
        Release(run);

        Assert.Equal(["clicked"], run.Game.Log);
    }

    [Fact]
    public void Without_cancel_on_input_a_key_press_during_a_drag_still_drops()
    {
        using var run = Run(game => Slots(game));
        DragTo(run, new Vector2(50f, 50f), new Vector2(150f, 50f));

        Interrupt(run, Interruption.Key);
        Release(run);

        Assert.Equal(["gem"], run.Game.Log);
    }

    private static UiView Tipped(float x, float y) => new Text("thing").Frame(100f, 100f).Background(Solid).Tooltip(new Text("tip").Frame(120f, 40f))
        .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: x > 0f ? Alignment.BottomTrailing : Alignment.TopLeading);

    [Fact]
    public void A_tooltip_waits_for_a_short_hover()
    {
        using var run = Run(_ => Tipped(0f, 0f));

        MoveTo(run, new Vector2(40f, 40f));
        run.Ticks(5);
        Assert.DoesNotContain(run.ShownText, shown => shown.Text == "tip");

        run.Ticks(15);
        Assert.Contains(run.ShownText, shown => shown.Text == "tip");
    }

    [Fact]
    public void A_tooltip_with_no_delay_shows_at_once()
    {
        using var run = Run(_ => new Text("thing").Frame(100f, 100f).Background(Solid).Tooltip(new Text("tip").Frame(120f, 40f), delay: 0f)
            .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading));

        MoveTo(run, new Vector2(40f, 40f));
        run.Ticks(1);

        Assert.Contains(run.ShownText, shown => shown.Text == "tip");
    }

    [Fact]
    public void A_tooltip_goes_away_on_a_press_and_stays_away()
    {
        using var run = Run(_ => Tipped(0f, 0f));
        MoveTo(run, new Vector2(40f, 40f));
        run.Ticks(20);

        Hold(run);
        Assert.DoesNotContain(run.ShownText, shown => shown.Text == "tip");

        Release(run);
        run.Ticks(20);
        Assert.DoesNotContain(run.ShownText, shown => shown.Text == "tip");
    }

    [Fact]
    public void A_tooltip_flips_away_from_the_window_edges()
    {
        using var run = Run(_ => Tipped(1f, 1f));
        var cursor = new Vector2(1270f, 710f);

        MoveTo(run, cursor);
        run.Ticks(20);

        var tip = run.ShownText.Single(shown => shown.Text == "tip").Frame;
        Assert.True(tip.Right <= cursor.X);
        Assert.True(tip.Bottom <= cursor.Y);
    }

    [Fact]
    public void Leaving_the_window_puts_away_the_tooltip_and_the_hover()
    {
        using var run = Run(game => Corner(new Pressable(look => new Text(look.Hovered ? "lit" : "dark").Frame(100f, 100f).Background(Solid))
            .Tooltip(new Text("tip"))));
        MoveTo(run, new Vector2(40f, 40f));
        run.Ticks(20);
        Assert.Contains(run.ShownText, shown => shown.Text == "tip");

        run.Input.LeaveWindow();
        run.Ticks(2);

        Assert.DoesNotContain(run.ShownText, shown => shown.Text == "tip");
        Assert.Contains(run.ShownText, shown => shown.Text == "dark");
    }

    [Fact]
    public void Leaving_the_window_stops_counting_as_over_the_interface()
    {
        bool over = true;
        using var run = Run(_ => Corner(new Text("panel").Frame(100f, 100f).Background(Solid)));
        run.Game.Watch = input =>
        {
            over = input.Mouse.OverUi;
            return false;
        };
        MoveTo(run, new Vector2(40f, 40f));
        run.Ticks(1);
        Assert.True(over);

        run.Input.LeaveWindow();
        run.Ticks(2);

        Assert.False(over);
    }

    [Fact]
    public void A_drag_the_game_owns_stays_the_games_over_a_panel()
    {
        bool over = true;
        using var run = Run(_ => new Text("panel").Frame(100f, 100f).Background(Solid)
            .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.BottomTrailing));
        run.Game.Watch = input =>
        {
            over = input.Mouse.OverUi;
            return false;
        };
        MoveTo(run, new Vector2(40f, 40f));
        Hold(run);

        MoveTo(run, new Vector2(1250f, 690f));
        run.Ticks(1);

        Assert.False(over);
    }

    [Fact]
    public void Text_over_a_maximum_wraps_and_makes_room_for_itself()
    {
        const string Long = "more than enough words to go past one short line of text";
        using var run = Run(_ => Corner(new VStack(HorizontalAlignment.Leading, 0f)
        {
            new Text(Long).Frame(maxWidth: 100f, alignment: Alignment.Leading).FixedSize(),
            new Text("below"),
        }));

        var text = run.ShownText.Single(shown => shown.Text == Long).Frame;
        Assert.True(Y(run, "below") >= text.Bottom - Close);
    }

    [Fact]
    public void A_click_stays_with_what_was_pressed_when_the_rows_change()
    {
        bool swapped = false;
        using var run = Run(game => Corner(swapped
            ? new Button("second", () => game.Log.Add("second"))
            : new Button("first", () => game.Log.Add("first"))));
        MoveTo(run, new Vector2(20f, 15f));
        Hold(run);

        swapped = true;
        run.Ticks(1);
        Release(run);

        Assert.Equal(["first"], run.Game.Log);
    }

    [Fact]
    public void A_view_that_is_both_ends_of_a_drag_does_not_drop_on_itself()
    {
        using var run = Run(game => Corner(new Text("slot").Frame(100f, 100f).Background(Solid)
            .DropTarget<Item>(item => game.Log.Add(item.Name))
            .Draggable(new Item("gem"))));

        DragTo(run, new Vector2(50f, 50f), new Vector2(70f, 50f));
        Release(run);

        Assert.Empty(run.Game.Log);
    }

    [Fact]
    public void The_wheel_over_a_sideways_strip_scrolls_the_page_around_it()
    {
        var strip = new ScrollView(Axis.Horizontal);
        for (int i = 0; i < 10; i++)
        {
            strip.Add(new Text($"cell {i}").Frame(90f, 40f));
        }

        var page = new ScrollView { strip.Frame(100f, 40f) };
        for (int i = 0; i < 10; i++)
        {
            page.Add(new Text($"row {i}").Frame(90f, RowHeight, alignment: Alignment.TopLeading));
        }

        using var run = Run(_ => Corner(page.Frame(100f, 100f)));
        float before = Y(run, "row 0");
        MoveTo(run, new Vector2(40f, 20f));

        run.Input.Scroll(-1f);
        run.Ticks(1);

        Assert.Equal(before - 48f, Y(run, "row 0"), Close);
    }

    private static UiView PanningRows(Func<int, UiView>? row = null)
    {
        var scroll = new ScrollView(Pans: true);
        for (int i = 0; i < 10; i++)
        {
            scroll.Add(row?.Invoke(i) ?? new Text($"row {i}").Frame(90f, RowHeight, alignment: Alignment.TopLeading));
        }

        return scroll.Frame(100f, 100f);
    }

    private static void MiddleDrag(HeadlessRun<PointerGame> run, Vector2 from, Vector2 to)
    {
        MoveTo(run, from);
        run.Input.Hold(MouseButton.Middle);
        run.Ticks(1);
        MoveTo(run, to);
    }

    [Fact]
    public void The_middle_button_drags_a_panning_scroll_view()
    {
        using var run = Run(_ => Corner(PanningRows()));

        MiddleDrag(run, new Vector2(40f, 80f), new Vector2(40f, 50f));
        Assert.Equal(10f, Y(run, "row 1"), Close);

        // It follows the cursor off the view, and stops at the end.
        MoveTo(run, new Vector2(300f, -900f));
        Assert.Equal(60f, Y(run, "row 9"), Close);
    }

    [Fact]
    public void A_pan_ends_when_its_button_lets_go()
    {
        using var run = Run(_ => Corner(PanningRows()));
        MiddleDrag(run, new Vector2(40f, 80f), new Vector2(40f, 50f));

        run.Input.Release(MouseButton.Middle);
        run.Ticks(1);
        MoveTo(run, new Vector2(40f, 10f));

        Assert.Equal(10f, Y(run, "row 1"), Close);
    }

    [Fact]
    public void The_left_button_drags_a_panning_scroll_view_from_where_nothing_takes_the_press()
    {
        using var run = Run(_ => Corner(PanningRows()));

        DragTo(run, new Vector2(40f, 80f), new Vector2(40f, 50f));

        Assert.Equal(10f, Y(run, "row 1"), Close);
    }

    [Fact]
    public void A_left_press_on_a_button_clicks_it_and_the_middle_button_pans_from_it()
    {
        using var run = Run(game => Corner(PanningRows(i =>
            new Text($"row {i}").Frame(90f, RowHeight, alignment: Alignment.TopLeading).Background(Solid).OnClick(() => game.Log.Add($"row {i}")))));

        DragTo(run, new Vector2(40f, 85f), new Vector2(40f, 95f));
        Release(run);
        Assert.Equal(0f, Y(run, "row 0"), Close);
        Assert.Equal(["row 2"], run.Game.Log);

        MiddleDrag(run, new Vector2(40f, 80f), new Vector2(40f, 50f));
        Assert.Equal(10f, Y(run, "row 1"), Close);
    }

    [Fact]
    public void A_drag_leaves_a_scroll_view_that_does_not_pan_alone()
    {
        using var run = Run(_ => Corner(Rows()));

        MiddleDrag(run, new Vector2(40f, 80f), new Vector2(40f, 50f));
        run.Input.Release(MouseButton.Middle);
        DragTo(run, new Vector2(40f, 80f), new Vector2(40f, 50f));

        Assert.Equal(0f, Y(run, "row 0"), Close);
    }

    [Fact]
    public void A_drag_pans_both_ways_through_a_sideways_view_inside_one_that_goes_down()
    {
        var across = new ScrollView(Axis.Horizontal, Pans: true)
        {
            new Text("mark").Padding(50f).Frame(300f, 300f, alignment: Alignment.TopLeading),
        };
        var down = new ScrollView(Pans: true) { across };
        using var run = Run(_ => Corner(down.Frame(100f, 100f)));

        MiddleDrag(run, new Vector2(60f, 60f), new Vector2(40f, 30f));

        var mark = run.ShownText.Single(shown => shown.Text == "mark").Frame;
        Assert.Equal(30f, mark.X, Close);
        Assert.Equal(20f, mark.Y, Close);
    }

    [Fact]
    public void A_pan_starts_from_where_the_wheel_left_the_view()
    {
        using var run = Run(_ => Corner(PanningRows()));
        MoveTo(run, new Vector2(40f, 80f));
        run.Input.Scroll(-1f);
        run.Ticks(1);

        MiddleDrag(run, new Vector2(40f, 80f), new Vector2(40f, 70f));

        Assert.Equal(22f, Y(run, "row 2"), Close);
    }

    [Fact]
    public void A_left_press_on_a_text_field_does_not_pan()
    {
        using var run = Run(_ => Corner(PanningRows(i => i == 1
            ? new TextField("Name", "", _ => { }).Frame(90f, RowHeight)
            : new Text($"row {i}").Frame(90f, RowHeight, alignment: Alignment.TopLeading))));

        DragTo(run, new Vector2(40f, 60f), new Vector2(40f, 30f));

        Assert.Equal(0f, Y(run, "row 0"), Close);
    }

    [Fact]
    public void A_held_thumb_keeps_the_view_when_the_middle_button_goes_down()
    {
        using var run = Run(_ => Corner(PanningRows()));
        DragTo(run, new Vector2(95f, 10f), new Vector2(95f, 28f));

        run.Input.Hold(MouseButton.Middle);
        run.Ticks(1);
        MoveTo(run, new Vector2(95f, 46f));

        Assert.Equal(10f, Y(run, "row 4"), Close);
    }
}
