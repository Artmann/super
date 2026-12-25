using System.Numerics;
using Microsoft.Extensions.DependencyInjection;
using StorybookExample;
using Super;
using Super.Testing;
using Super.Ui;
using static Storybook.Tests.StoryRuns;

namespace Storybook.Tests;

/// <summary>The layout and container pages.</summary>
public sealed class LayoutStoryTests
{
    [Fact]
    public void The_art_panels_story_asks_for_the_textured_theme_until_it_has_it()
    {
        const string note = "This theme draws boxes. Pick Textured at the top right to see these drawn from art.";
        using var run = Open(new StoryChoice("art-panels"));
        Assert.True(Shows(run, note), "The dark theme has no art, so the story should say so.");
        Assert.False(Shows(run, "SliceScale 2"));

        Click(run, "theme-textured");
        // The 9-slice specimen is the last, below the fold of a small window.
        run.Input.MoveMouse(new Vector2(run.ScreenSize.X / 2, run.ScreenSize.Y / 2));
        run.Input.Scroll(-40f);
        run.Ticks(2);

        Assert.False(Shows(run, note));
        Assert.True(Shows(run, "SliceScale 2"), "With art, the story should show the card's picture as a 9-slice.");
    }

    [Fact]
    public void The_layers_story_brings_the_middle_badge_back_without_moving_the_last()
    {
        using var run = Open(new StoryChoice("layers"));
        var last = run.ShownText.Single(shown => shown.Text == "Last").Frame;
        Assert.False(Shows(run, "Middle"), "The middle badge starts hidden.");

        ClickControl(run, "hide");

        Assert.True(Shows(run, "Middle"));
        Assert.Equal(last, run.ShownText.Single(shown => shown.Text == "Last").Frame);
    }

    [Fact]
    public void The_lazy_lists_story_makes_only_the_rows_near_the_screen_as_it_scrolls()
    {
        using var run = Open(new StoryChoice("lazy-lists"));
        run.Ticks(2);
        Assert.True(Shows(run, "Player 1"));
        int made = run.Elements.Count(element => element.Label.StartsWith("Player ", StringComparison.Ordinal));
        Assert.InRange(made, 8, 100);

        var first = run.ShownText.Single(shown => shown.Text == "Player 1").Frame;
        run.Input.MoveMouse(new Vector2(first.X + 20f, first.Y + 100f) * run.UiScale);
        for (int i = 0; i < 10; i++)
        {
            run.Input.Scroll(-20f);
            run.Ticks(2);
        }

        Assert.False(Shows(run, "Player 1"), "Scrolling should take the first row out of sight.");
        var shown = run.ShownText.Where(text => text.Text.StartsWith("Player ", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(shown);
        Assert.InRange(run.Elements.Count(element => element.Label.StartsWith("Player ", StringComparison.Ordinal)), 8, 100);
    }

    [Fact]
    public void The_forms_story_opens_its_advanced_audio_settings()
    {
        using var run = Open(new StoryChoice("forms"));
        Assert.False(Shows(run, "Mono"));

        ClickAt(run, Role(run, UiRole.Disclosure, "Advanced").Frame);

        Assert.True(Shows(run, "Mono"));
        Assert.Equal(true, Role(run, UiRole.Disclosure, "Advanced").Checked);
    }

    [Fact]
    public void The_tabs_story_shows_the_tab_clicked()
    {
        using var run = Open(new StoryChoice("tabs"));
        Assert.False(Shows(run, "Speakers"));

        ClickAt(run, Role(run, UiRole.Tab, "Audio").Frame);

        Assert.True(Shows(run, "Speakers"));
    }

    [Fact]
    public void The_navigation_story_goes_two_pages_deep_and_escape_comes_back_one()
    {
        using var run = Open(new StoryChoice("navigation"));
        ClickControl(run, "graphics");
        ClickControl(run, "advanced");
        Assert.True(Shows(run, "Shadow cascades"));

        Press(run, Key.Escape);

        Assert.True(Shows(run, "Quality"));
        Assert.Equal("Graphics", run.Elements.Single(element => element.Role == UiRole.Navigation).Label);
    }

    [Fact]
    public void The_guards_story_swaps_the_panel_that_fails_and_tries_it_again()
    {
        using var run = Open(new StoryChoice("guards"));
        Assert.True(Shows(run, "Rain until dusk"), "The panel that works should be drawn beside the one that fails.");
        Assert.True(Shows(run, "Trading read a price that isn't there."));

        Click(run, "try-again");
        Assert.True(Shows(run, "Trading can't be shown"), "It fails twice before it works.");
        Click(run, "try-again");

        Assert.True(Shows(run, "Salt sells high in Port Brine"));
        Assert.False(Shows(run, "Trading can't be shown"));
    }
}
