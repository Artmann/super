namespace Super.Tests.Web;

public class WebGameTests
{
    [Theory]
    [InlineData("--screenshot", "a.png")]
    [InlineData("--record", "a.mp4", "--seconds", "2")]
    [InlineData("--profile", "a.txt")]
    [InlineData("--bake")]
    [InlineData("--bake-check")]
    [InlineData("--check-content")]
    public void Window_only_arguments_are_refused_with_a_sentence(params string[] args)
    {
        var (_, refusal) = WebGame.Arguments(args);

        Assert.Equal($"A browser can't run {args[0]}, which needs the desktop, so the game plays instead.", refusal);
    }

    // Each of these makes GameArguments.Parse throw on its own, which would stop the page before it said why.
    [Theory]
    [InlineData("--record", "a.mp4")]
    [InlineData("--ticks", "40")]
    [InlineData("--profile", "a.txt", "--stats")]
    [InlineData("--frames", "10")]
    [InlineData("--bake-quality", "high")]
    public void Window_only_arguments_that_need_others_still_let_the_game_play(params string[] args)
    {
        Assert.ThrowsAny<ArgumentException>(() => GameArguments.Parse(args));

        var (arguments, refusal) = WebGame.Arguments(args);

        Assert.Equal($"A browser can't run {args[0]}, which needs the desktop, so the game plays instead.", refusal);
        Assert.Null(arguments.RecordPath);
        Assert.Null(arguments.ProfilePath);
        Assert.Null(arguments.Ticks);
    }

    [Fact]
    public void The_arguments_a_browser_can_run_are_kept()
    {
        var (arguments, refusal) = WebGame.Arguments(["--profile", "a.txt", "--seed", "3", "--log-input", "--stats"]);

        Assert.Equal("A browser can't run --profile, which needs the desktop, so the game plays instead.", refusal);
        Assert.Equal(3, arguments.Seed);
        Assert.True(arguments.LogInput);
        Assert.True(arguments.Stats);
    }

    [Fact]
    public void Arguments_a_browser_can_run_are_not_refused()
    {
        Assert.Null(WebGame.Arguments(["--seed", "3", "--log-input", "--stats"]).Refusal);
    }
}
