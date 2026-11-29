namespace Super.Tests.Web;

public class WebGameTests
{
    [Theory]
    [InlineData("--screenshot", "a.png")]
    [InlineData("--record", "a.mp4", "--seconds", "2")]
    [InlineData("--profile", "a.txt")]
    [InlineData("--bake")]
    [InlineData("--bake-check")]
    public void Window_only_arguments_are_refused_with_a_sentence(params string[] args)
    {
        string? refusal = WebGame.Refuse(GameArguments.Parse(args));

        Assert.Equal($"A browser can't run {args[0]}, which needs the desktop, so the game plays instead.", refusal);
    }

    [Fact]
    public void Arguments_a_browser_can_run_are_not_refused()
    {
        Assert.Null(WebGame.Refuse(GameArguments.Parse(["--seed", "3", "--log-input", "--stats"])));
    }
}
