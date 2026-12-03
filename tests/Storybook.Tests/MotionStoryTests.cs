using System.Numerics;
using Microsoft.Extensions.DependencyInjection;
using StorybookExample;
using Super;
using Super.Testing;
using Super.Ui;
using static Storybook.Tests.StoryRuns;

namespace Storybook.Tests;

/// <summary>The motion pages.</summary>
public sealed class MotionStoryTests
{
    [Fact]
    public void Turning_animations_off_on_the_animation_page_stops_everything_on_it_moving()
    {
        using var run = Open(new StoryChoice("animation"));
        // The spinner and the sweeping bar under Waiting keep moving for as long as they show.
        Assert.True(run.Animating, "The page should be moving with animations on.");

        ClickControl(run, "animations");

        Assert.Equal(false, run.Element("animations").Checked);
        Assert.False(run.Animating, "Nothing should move with animations off.");
    }

    [Fact]
    public void The_animation_pages_health_drops_by_30_a_hit_and_heals_to_full()
    {
        using var run = Open(new StoryChoice("animation"));
        // The health bar is the last specimen, below the fold of a small window.
        run.Input.MoveMouse(new Vector2(run.ScreenSize.X / 2, run.ScreenSize.Y / 2));
        run.Input.Scroll(-40f);
        run.Ticks(2);
        Assert.True(Shows(run, "100"), "The health should be in sight once scrolled to.");

        ClickControl(run, "hit");
        ClickControl(run, "hit");
        Assert.True(Shows(run, "40"));

        ClickControl(run, "heal");

        Assert.True(Shows(run, "100"));
    }
}
