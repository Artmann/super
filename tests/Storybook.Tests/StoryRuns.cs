using System.Numerics;
using Microsoft.Extensions.DependencyInjection;
using StorybookExample;
using Super;
using Super.Testing;
using Super.Ui;

namespace Storybook.Tests;

/// <summary>Opening a story headless and clicking, pressing and reading what it shows.</summary>
internal static class StoryRuns
{
    internal static HeadlessRun<StorybookGame> Open(StoryChoice choice)
    {
        var run = HeadlessGame.Create<StorybookGame>(1, services => services.AddSingleton(choice));
        run.Ticks(1);
        return run;
    }

    /// <summary>Clicks the middle of the view with this id, and lets the click land.</summary>
    internal static void Click(HeadlessRun<StorybookGame> run, string id)
    {
        var frame = run.FrameOf(id);
        run.Input.Click(MouseButton.Left, at: new Vector2(frame.X + frame.Width / 2, frame.Y + frame.Height / 2) * run.UiScale);
        run.Ticks(2);
    }

    internal static bool Shows(HeadlessRun<StorybookGame> run, string text) => run.ShownText.Any(shown => shown.Text == text);

    /// <summary>Clicks a control this far across it, halfway down, and lets the click land.</summary>
    internal static void ClickControl(HeadlessRun<StorybookGame> run, string id, float across = 0.5f) =>
        ClickAt(run, run.Element(id).Frame, across);

    internal static void ClickAt(HeadlessRun<StorybookGame> run, UiRect frame, float across = 0.5f)
    {
        run.Input.Click(MouseButton.Left, at: new Vector2(frame.X + frame.Width * across, frame.Y + frame.Height / 2) * run.UiScale);
        run.Ticks(1);
        run.Input.Release(MouseButton.Left);
        run.Ticks(2);
    }

    internal static void Press(HeadlessRun<StorybookGame> run, Key key)
    {
        run.Input.Press(key);
        run.Ticks(2);
    }

    internal static UiElement Role(HeadlessRun<StorybookGame> run, UiRole role, string label) =>
        run.Elements.Single(element => element.Role == role && element.Label == label);
}
