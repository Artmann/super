using System.Numerics;
using Microsoft.Extensions.DependencyInjection;
using StorybookExample;
using Super;
using Super.Testing;
using Super.Ui;
using static Storybook.Tests.StoryRuns;

namespace Storybook.Tests;

/// <summary>The HUD page and the showcase screens.</summary>
public sealed class ShowcaseStoryTests
{
    [Fact]
    public void Turning_right_twice_brings_east_to_the_middle_of_the_compass()
    {
        using var run = Open(new StoryChoice("compass-and-map"));
        Assert.False(Shows(run, "E"), "Facing north, east is past the end of the compass.");

        Click(run, "turn-right");
        Click(run, "turn-right");

        var compass = run.FrameOf("compass");
        var east = run.ShownText.Single(shown => shown.Text == "E").Frame;
        Assert.Equal(compass.X + compass.Width / 2f, east.X + east.Width / 2f, 0.5f);
    }

    [Fact]
    public void The_settings_screen_says_applied_until_something_changes()
    {
        using var run = Open(new StoryChoice("settings"));
        Assert.False(Shows(run, "Applied."));

        ClickControl(run, "apply");
        Assert.True(Shows(run, "Applied."));

        ClickControl(run, "fullscreen");
        Assert.Equal(false, run.Element("fullscreen").Checked);
        Assert.False(Shows(run, "Applied."), "A change after applying should take the note away.");
    }

    [Fact]
    public void The_settings_screen_resets_to_its_defaults()
    {
        using var run = Open(new StoryChoice("settings"));
        ClickControl(run, "fullscreen");
        Assert.Equal(false, run.Element("fullscreen").Checked);

        ClickControl(run, "reset");
        Assert.Equal(false, run.Element("fullscreen").Checked);

        var reset = run.Element("reset").Frame;
        run.Input.MoveMouse(new Vector2(reset.X + reset.Width / 2, reset.Y + reset.Height / 2) * run.UiScale);
        run.Ticks(1);
        run.Input.Hold(MouseButton.Left);
        run.Ticks(60);
        run.Input.Release(MouseButton.Left);
        run.Ticks(2);

        Assert.Equal(true, run.Element("fullscreen").Checked);
    }

    [Fact]
    public void The_settings_screen_warns_when_a_rebound_key_clashes()
    {
        using var run = Open(new StoryChoice("settings"));
        ClickAt(run, run.Elements.Single(element => element.Role == UiRole.Tab && element.Label == "Controls").Frame);
        Assert.False(Shows(run, "Also Interact"));

        ClickAt(run, Role(run, UiRole.Button, "Jump").Frame);
        Press(run, Key.E);

        Assert.True(Shows(run, "Also Interact"));
        Assert.True(Shows(run, "Also Jump"));
    }

    [Fact]
    public void The_title_screen_goes_on_to_the_menu_and_the_press_picks_nothing_there()
    {
        using var run = Open(new StoryChoice("title-screen"));
        Assert.True(Shows(run, "Press any button"));

        Press(run, Key.Enter);
        run.Ticks(30);

        Assert.False(Shows(run, "Press any button"));
        Assert.True(Shows(run, "Pick something to start."), "The menu should take the title's place, with nothing picked.");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_loading_screen_asks_for_a_button_once_it_has_loaded()
    {
        using var run = Open(new StoryChoice("loading-screen"));
        Assert.False(Shows(run, "Press any button"));

        run.Ticks(9 * 60);

        Assert.True(Shows(run, "Press any button"));
        Assert.True(Shows(run, "100%"));
    }

    [Fact]
    public void Opening_a_chest_on_the_hud_shows_the_achievement()
    {
        using var run = Open(new StoryChoice("hud"));
        Assert.False(Shows(run, "Light fingers"));

        ClickControl(run, "open-chest");

        Assert.True(Shows(run, "Light fingers"));
    }

    [Fact]
    public void The_inventory_shows_the_details_of_the_item_picked()
    {
        using var run = Open(new StoryChoice("inventory"));
        Assert.True(Shows(run, "A plain blade, well kept. It holds an edge."));

        ClickControl(run, "item-3");

        Assert.True(Shows(run, "Mends a third of your health over a few seconds."));
        Assert.True(Shows(run, "Drink"), "A potion is drunk, not equipped.");
    }

    [Fact]
    public void The_main_menu_asks_before_quitting_and_cancel_stays()
    {
        using var run = Open(new StoryChoice("main-menu"));
        ClickControl(run, "menu-quit");
        Assert.True(Shows(run, "Quit to the desktop?"));

        Press(run, Key.Escape);

        Assert.True(Shows(run, "You stayed."));
        Assert.False(Shows(run, "Quit to the desktop?"));
    }

    [Fact]
    public void The_hud_hotbar_picks_the_slot_clicked()
    {
        using var run = Open(new StoryChoice("hud"));
        Assert.Equal(true, run.Element("hotbar-1").Checked);

        ClickControl(run, "hotbar-4");

        Assert.Equal(true, run.Element("hotbar-4").Checked);
        Assert.Equal(false, run.Element("hotbar-1").Checked);
    }

    [Fact]
    public void The_character_creator_creates_only_with_a_name_and_every_point_spent()
    {
        using var run = Open(new StoryChoice("character-creator"));
        Assert.True(run.Element("create").Disabled);
        Assert.True(Shows(run, "Give them a name."));

        ClickControl(run, "hero-name");
        run.Input.Type("Wren");
        run.Ticks(2);
        Assert.True(Shows(run, "6 points to spend."));
        Assert.True(run.Element("create").Disabled);

        for (int i = 0; i < 6; i++)
        {
            // The plus button is the last thing along the stepper's row.
            var stepper = run.Element("strength").Frame;
            ClickAt(run, stepper, across: 1f - 12f / stepper.Width);
        }

        Assert.Equal("7", run.Element("strength").Value);
        Assert.True(Shows(run, "Ready."));
        Assert.False(run.Element("create").Disabled);

        ClickControl(run, "create");

        Assert.True(Shows(run, "Wren sets out from the coast."));

        // A colour picked after creating makes a new character, who hasn't set out yet.
        ClickControl(run, "colour-2");
        Assert.False(Shows(run, "Wren sets out from the coast."));
    }
}
