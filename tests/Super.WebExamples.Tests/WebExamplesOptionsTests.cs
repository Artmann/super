namespace Super.WebExamples.Tests;

public class WebExamplesOptionsTests
{
    [Fact]
    public void Parse_reads_every_option()
    {
        var options = WebExamplesOptions.Parse(["--only", "Hamlet, Reef", "--aot", "--own-trim", "--no-pictures", "--no-serve", "--check"]);

        Assert.Equal(["Hamlet", "Reef"], options.Only);
        Assert.True(options.Aot);
        Assert.True(options.OwnTrim);
        Assert.False(options.Pictures);
        Assert.True(options.Publish);
        Assert.False(options.Serve);
        Assert.True(options.Check);
    }

    [Fact]
    public void Parse_check_checks_without_publishing_or_serving()
    {
        var options = WebExamplesOptions.Parse(["check"]);

        Assert.True(options.Check);
        Assert.False(options.Publish);
        Assert.False(options.Serve);
    }

    [Fact]
    public void Parse_with_nothing_publishes_every_example_with_pictures_then_serves_them()
    {
        var options = WebExamplesOptions.Parse([]);

        Assert.Empty(options.Only);
        Assert.False(options.Aot);
        Assert.False(options.OwnTrim);
        Assert.True(options.Pictures);
        Assert.True(options.Publish);
        Assert.True(options.Serve);
    }

    [Fact]
    public void Parse_serve_serves_without_publishing()
    {
        var options = WebExamplesOptions.Parse(["serve"]);

        Assert.False(options.Publish);
        Assert.True(options.Serve);
    }

    [Fact]
    public void Parse_refuses_an_unknown_argument_and_says_which()
    {
        var error = Assert.Throws<ArgumentException>(() => WebExamplesOptions.Parse(["--fast"]));

        Assert.Equal("Unknown argument '--fast'. Run with --help for the options.", error.Message);
    }

    [Fact]
    public void Parse_refuses_only_without_names()
    {
        var error = Assert.Throws<ArgumentException>(() => WebExamplesOptions.Parse(["--only"]));

        Assert.Equal("--only needs the examples' names, such as --only Hamlet,Reef.", error.Message);
    }
}
