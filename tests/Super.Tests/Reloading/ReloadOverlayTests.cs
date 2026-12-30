using System.Numerics;
using Rendition;
using Super.Ui;

namespace Super.Tests.Reloading;

public sealed class ReloadOverlayTests : IDisposable
{
    private const string Fresh = "Up to date · started just now";

    private readonly GameHost<Scored> _host = new(1, 30, null) { KeepsRunningAfterErrors = true, Errors = TextWriter.Null };

    private sealed class Scored(Input input) : IGame
    {
        public UiView Kept { get; } = new Text("Score 12");

        public bool Breaks { get; set; }

        public bool BreaksUi { get; set; }

        public UiView? Ui => BreaksUi ? throw new InvalidOperationException("Ui broke") : Kept;

        public bool? MouseOverUi { get; private set; }

        public Vector2 Mouse { get; private set; }

        public void Update(GameTime time)
        {
            MouseOverUi = input.Mouse.OverUi;
            Mouse = input.Mouse.Position;
            if (Breaks)
            {
                throw new InvalidOperationException("Broke");
            }
        }

        public void Draw(View view)
        {
        }
    }

    public void Dispose() => _host.Dispose();

    private ReloadStatus Reloads => _host.DrawSteps.Interface.Reloads;

    private void Watch()
    {
        Reloads.Watch(CodeReloads.DotnetWatch, restarted: false);
        Reloads.Saves.Ready = true;
    }

    private string[] Shown()
    {
        _host.Draw(1f);
        return [.. _host.Ui.ShownText.Select(text => text.Text)];
    }

    [Fact]
    public void A_game_that_is_not_run_from_source_shows_no_line()
    {
        Assert.Equal(["Score 12"], Shown());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_line_shows_over_the_games_interface(bool showsBakes)
    {
        _host.DrawSteps.Interface.ShowsBakes = showsBakes;
        Watch();

        Assert.Equal(["Score 12", Fresh], Shown());

        Reloads.Shown = false;
        Assert.Equal(["Score 12"], Shown());
    }

    [Fact]
    public void The_line_shows_beside_what_bakes_and_the_stats()
    {
        _host.DrawSteps.Interface.ShowsBakes = true;
        _host.DrawSteps.Interface.BakeProgress = new BakeProgress("cottage", 0.5f, 0, 1f);
        _host.Stats.Shown = true;
        Watch();

        string[] shown = Shown();

        Assert.Contains("Baking cottage, 50%", shown);
        Assert.Contains("Frame", shown);
        Assert.Contains(Fresh, shown);
    }

    [Fact]
    public void The_line_follows_what_was_saved()
    {
        Watch();
        Shown();

        Reloads.ContentBroken = true;

        Assert.Equal(["Score 12", "Content not reloaded · see the console"], Shown());
    }

    [Fact]
    public void The_line_is_at_the_top_left_and_leaves_that_to_the_error_when_the_game_stops()
    {
        Watch();
        Shown();
        var playing = Line();
        Assert.InRange(playing.X, 0f, 60f);
        Assert.InRange(playing.Y, 0f, 60f);

        _host.Game.Breaks = true;
        _host.Tick();
        Assert.Contains("The game stopped", Shown());

        var stopped = Line();
        Assert.InRange(stopped.X + stopped.Width, _host.ScreenWidth - 60f, _host.ScreenWidth);
        Assert.InRange(stopped.Y + stopped.Height, _host.ScreenHeight - 60f, _host.ScreenHeight);

        UiRect Line() => _host.Ui.ShownText.Single(text => text.Text == Fresh).Frame;
    }

    [Fact]
    public void The_dot_is_green_when_all_is_in_yellow_while_it_waits_and_red_when_there_is_something_to_do()
    {
        var good = Dot(ReloadTone.Good);
        var busy = Dot(ReloadTone.Busy);
        var bad = Dot(ReloadTone.Bad);

        Assert.True(good.Y > good.X && good.Y > good.Z, $"{good} is not green");
        Assert.True(busy.X > 2f * busy.Z && busy.Y > 2f * busy.Z, $"{busy} is not yellow");
        Assert.True(bad.X > 1.5f * bad.Y && bad.X > 1.5f * bad.Z, $"{bad} is not red");

        // The only thing on screen as small as the dot, with no text beside it.
        static Vector4 Dot(ReloadTone tone)
        {
            var tree = new UiTree();
            tree.Update(new ReloadOverlay().For(new ReloadLine(tone, ""), stopped: false), 400, 300);
            return Assert.Single(tree.Quads.ToArray(), quad => quad.Size.X < 12f).Color;
        }
    }

    [Fact]
    public void The_line_shows_beside_the_error_when_the_interface_broke()
    {
        Watch();
        _host.Game.BreaksUi = true;

        string[] shown = Shown();

        Assert.Contains("InvalidOperationException: Ui broke", shown);
        Assert.Contains(Fresh, shown);
    }

    [Fact]
    public void The_line_is_left_out_of_screenshots_and_recordings()
    {
        Watch();
        _host.Capture.Screenshot(Path.Combine(Path.GetTempPath(), "never-written.png"));

        Assert.Equal(["Score 12"], Shown());
    }

    [Fact]
    public void The_pointer_passes_through_the_line()
    {
        Watch();
        Shown();
        var line = _host.Ui.ShownText.Single(text => text.Text == Fresh).Frame;

        var onLine = new Vector2(line.X + 5f, line.Y + 5f);

        _host.Input.Mouse.Feed.MouseMoved(onLine);
        _host.Draw(1f);
        _host.Tick();

        Assert.Equal(onLine, _host.Game.Mouse);
        Assert.False(_host.Game.MouseOverUi);
    }
}
