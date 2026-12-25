using System.Numerics;
using Microsoft.Extensions.DependencyInjection;
using StorybookExample;
using Super;
using Super.Testing;
using Super.Ui;
using static Storybook.Tests.StoryRuns;

namespace Storybook.Tests;

/// <summary>Opening stories, the sidebar, the theme switch and the command line.</summary>
public sealed class StorybookTests
{
    public static TheoryData<string> StoryIds => new(Stories.All.Select(story => story.Id));

    [Theory]
    [MemberData(nameof(StoryIds))]
    public void Every_story_opens_in_every_theme_with_its_title_on_the_page(string id)
    {
        foreach (var theme in Enum.GetValues<StoryTheme>())
        {
            using var run = Open(new StoryChoice(id, theme));

            Assert.Equal(id, run.Game.Story.Id);
            Assert.Equal(run.Game.ThemeFor(theme), run.Game.Theme);
            // As the page's title, right of the sidebar, which scrolls, so a story far down it can be out of sight there,
            // and in the header, since a showcase such as Settings has a heading of its own with the same name.
            Assert.Single(run.ShownText, shown => shown.Text == run.Game.Story.Name && shown.Frame.X > 232f && shown.Frame.Y < 100f);
        }
    }

    [Fact]
    public void With_no_choice_it_opens_the_first_story_in_the_dark_theme()
    {
        using var run = Open(new StoryChoice());

        Assert.Equal(Stories.All[0], run.Game.Story);
        Assert.Equal(Theme.Dark, run.Game.Theme);
    }

    [Fact]
    public void Every_story_has_an_id_of_its_own()
    {
        var ids = Stories.All.Select(story => story.Id).ToArray();

        Assert.Equal(ids.Length, ids.Distinct().Count());
    }

    [Fact]
    public void A_story_id_is_its_name_in_lower_case_with_dashes()
    {
        Assert.Equal("key-hints", Stories.All.Single(story => story.Name == "Key hints").Id);
    }

    [Fact]
    public void Clicking_a_story_in_the_sidebar_opens_it()
    {
        using var run = Open(new StoryChoice("typography"));
        Assert.False(Shows(run, "Beside text"));

        Click(run, "badges");

        Assert.Equal("badges", run.Game.Story.Id);
        Assert.True(Shows(run, "Beside text"), "The badges story should be on the page.");
    }

    [Fact]
    public void The_theme_switch_changes_the_theme_both_ways()
    {
        using var run = Open(new StoryChoice());

        Click(run, "theme-light");
        Assert.Equal(Theme.Light, run.Game.Theme);

        Click(run, "theme-dark");
        Assert.Equal(Theme.Dark, run.Game.Theme);
    }

    [Fact]
    public void The_theme_switch_picks_the_textured_theme_whose_panels_are_art()
    {
        using var run = Open(new StoryChoice());

        Click(run, "theme-textured");

        Assert.Same(run.Game.TexturedTheme, run.Game.Theme);
        Assert.NotNull(run.Game.Theme.Panels.Card);
        Assert.NotNull(run.Game.Theme.Panels.Popup);
        Assert.NotNull(run.Game.Theme.Panels.Button);
    }

    [Fact]
    public void The_command_line_picks_the_story_and_theme_and_leaves_other_options_alone()
    {
        var choice = StoryChoice.Parse(["--seed", "4", "--story", "badges", "--theme", "light", "--ticks", "2"]);

        Assert.Equal(new StoryChoice("badges", StoryTheme.Light), choice);
    }

    [Fact]
    public void The_command_line_picks_the_textured_theme()
    {
        Assert.Equal(StoryTheme.Textured, StoryChoice.Parse(["--theme", "textured"]).Theme);
    }

    [Fact]
    public void The_dark_theme_can_be_asked_for_by_name()
    {
        Assert.Equal(StoryTheme.Dark, StoryChoice.Parse(["--theme", "light", "--theme", "dark"]).Theme);
    }

    [Fact]
    public void A_theme_other_than_the_three_is_refused()
    {
        var error = Assert.Throws<ArgumentException>(() => StoryChoice.Parse(["--theme", "blue"]));

        Assert.Equal("--theme takes dark, light or textured, not \"blue\".", error.Message);
    }

    [Fact]
    public void An_option_without_its_value_is_refused()
    {
        var error = Assert.Throws<ArgumentException>(() => StoryChoice.Parse(["--story"]));

        Assert.Equal("--story needs a value after it.", error.Message);
    }

    [Fact]
    public void An_unknown_story_is_refused_with_the_ones_there_are()
    {
        var error = Assert.Throws<ArgumentException>(() => Stories.Find("spreadsheets"));

        Assert.StartsWith("There's no story \"spreadsheets\". The stories are typography, colours,", error.Message);
        Assert.EndsWith("key-hints, buttons, toggles, sliders, steppers, pickers, game-controls, progress, gauges, text-fields, focus, prompts, touch, menus, dialogs, sheets, toasts, layers, grids, flows, lazy-lists, lists, tables, cards, forms, tabs, navigation, art-panels, guards, animation, game-feel, dialogue, title-cards, subtitles, compass-and-map, title-screen, loading-screen, settings, inventory, main-menu, hud, character-creator.", error.Message);
    }
}
