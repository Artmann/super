using System.Numerics;
using Microsoft.Extensions.DependencyInjection;
using StorybookExample;
using Super;
using Super.Testing;
using Super.Ui;
using static Storybook.Tests.StoryRuns;

namespace Storybook.Tests;

/// <summary>The keyboard, gamepad and touch pages.</summary>
public sealed class KeyboardStoryTests
{
    [Fact]
    public void The_focus_story_moves_round_the_locked_level_with_the_arrows_and_presses_with_enter()
    {
        using var run = Open(new StoryChoice("focus"));
        Assert.True(run.Element("level-1").Focused);

        // The first arrow only shows the ring; then down to level 4 and right past locked level 5.
        Press(run, Key.Right);
        Press(run, Key.Down);
        Press(run, Key.Right);
        Assert.True(run.Element("level-6").Focused);

        Press(run, Key.Enter);
        Assert.True(Shows(run, "Pressed: Level 6. Level 5 is locked, so focus passes it by."));
    }

    [Fact]
    public void The_text_fields_story_signs_in_with_tab_and_enter()
    {
        using var run = Open(new StoryChoice("text-fields"));
        // The form is the last card, below the fold of a small window.
        var name = run.FrameOf("name");
        run.Input.MoveMouse(new Vector2(name.X + name.Width / 2, name.Y + name.Height / 2) * run.UiScale);
        run.Input.Scroll(-20f);
        run.Ticks(2);

        Click(run, "account");
        run.Input.Type("Ada");
        run.Ticks(2);
        Press(run, Key.Tab);
        run.Input.Type("engine");
        run.Ticks(2);
        Press(run, Key.Enter);

        Assert.Equal("Ada", run.Element("account").Value);
        Assert.Equal("••••••", run.Element("secret").Value);
        Assert.True(Shows(run, "Signed in as Ada."));
    }

    [Fact]
    public void The_focus_and_typing_scripts_end_on_level_6_and_with_a_name_typed()
    {
        using var focus = Open(new StoryChoice("focus"));
        focus.Play(focus.Game.Scripts["focus"]);
        focus.Ticks(20);
        Assert.True(focus.Element("level-6").Focused);

        using var typing = Open(new StoryChoice("text-fields"));
        typing.Play(typing.Game.Scripts["typing"]);
        typing.Ticks(30);
        Assert.Equal("Ada Lovelace", typing.Element("name").Value);
        Assert.Equal(new string('•', 7), typing.Element("password").Value);
    }

    [Fact]
    public void The_touch_script_flings_the_quests_then_picks_one_and_pins_another()
    {
        using var run = Open(new StoryChoice("touch"));
        float top = run.FrameOf("quest-1").Y;

        run.Play(run.Game.Scripts["touch"]);
        run.Ticks(80);

        Assert.True(run.FrameOf("quest-1").Y < top - 400f, $"The swipe should fling the list well on, but quest 1 went from {top} to {run.FrameOf("quest-1").Y}.");
        Assert.True(Shows(run, "Picked: Ravens over the keep. Pinned: A crown of reeds."));
    }
}
