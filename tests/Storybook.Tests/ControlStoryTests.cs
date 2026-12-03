using System.Numerics;
using Microsoft.Extensions.DependencyInjection;
using StorybookExample;
using Super;
using Super.Testing;
using Super.Ui;
using static Storybook.Tests.StoryRuns;

namespace Storybook.Tests;

/// <summary>The controls pages: toggles, sliders and pickers.</summary>
public sealed class ControlStoryTests
{
    [Fact]
    public void The_toggles_story_keeps_what_its_switches_are_set_to()
    {
        using var run = Open(new StoryChoice("toggles"));
        Assert.Equal(false, run.Element("subtitles").Checked);

        ClickControl(run, "subtitles");

        Assert.Equal(true, run.Element("subtitles").Checked);
        Assert.Equal(true, run.Element("music").Checked);
    }

    [Fact]
    public void The_sliders_story_moves_its_volume_to_where_the_track_is_pressed()
    {
        using var run = Open(new StoryChoice("sliders"));
        Assert.Equal("0.7", run.Element("volume").Value);

        // The far left of the track is past the thumb's half width, so it reads as none.
        ClickControl(run, "volume", across: 0f);

        Assert.Equal("0", run.Element("volume").Value);
    }

    [Fact]
    public void The_pickers_story_picks_the_difficulty_clicked()
    {
        using var run = Open(new StoryChoice("pickers"));
        var hard = run.Elements.Single(element => element.Role == UiRole.Option && element.Label == "Hard");

        ClickAt(run, hard.Frame);

        Assert.Equal("Hard", run.Element("difficulty").Value);
    }
}
