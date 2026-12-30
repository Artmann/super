using Super.Testing;

namespace Super.Tests;

/// <summary>Whether the newest content is in the game, as <see cref="ContentLive"/> knows it.</summary>
public class ContentHealthTests
{
    private static (Content Content, MemoryContent Files) Items()
    {
        var files = new MemoryContent { ["items/axe.json"] = LiveReloadTests.Axe(1) };
        var content = new Content(files);
        content.LoadAll<LiveReloadTests.Item>("items");
        return (content, files);
    }

    [Fact]
    public void A_mistake_fails_until_a_reload_reads_everything()
    {
        var (content, files) = Items();
        Assert.False(content.Data.Live.Failing);

        files["items/axe.json"] = "{ \"id\": \"axe\", \"power\": \"lots\" }";
        content.Data.Reload(TextWriter.Null);
        Assert.True(content.Data.Live.Failing);
        Assert.Equal(0, content.Data.Live.GoodReloads);

        files["items/axe.json"] = LiveReloadTests.Axe(2);
        content.Data.Reload(TextWriter.Null);
        Assert.False(content.Data.Live.Failing);
        Assert.Equal(1, content.Data.Live.GoodReloads);
    }

    [Fact]
    public void A_file_still_being_saved_is_neither_a_failure_nor_a_good_reload()
    {
        var memory = new MemoryContent { ["items/axe.json"] = LiveReloadTests.Axe(1) };
        var files = new LiveReloadTests.Flaky(memory);
        var content = new Content(files);
        content.LoadAll<LiveReloadTests.Item>("items");

        files.Locked = true;
        content.Data.Reload(TextWriter.Null);

        Assert.False(content.Data.Live.Failing);
        Assert.Equal(0, content.Data.Live.GoodReloads);
    }

    [Fact]
    public void A_failed_cook_fails_until_one_works_and_is_no_reload_by_itself()
    {
        var (content, _) = Items();
        var live = content.Data.Live;

        live.HeardCook("Not cooked: 1 errors. Took 0.1 s.");
        Assert.True(live.Failing);

        live.HeardCook("items/axe.json:1: power must be a number");
        Assert.True(live.Failing);

        live.HeardCook("Cooked. 0 cooked, 4 from cache, in 0.1 s.");
        Assert.False(live.Failing);
        Assert.Equal(0, live.GoodReloads);
    }

    [Fact]
    public void A_cook_that_tries_again_by_itself_has_not_failed()
    {
        var (content, _) = Items();

        content.Data.Live.HeardCook("Not cooked: axe.json is being used by another process. Trying again.");

        Assert.False(content.Data.Live.Failing);
    }

    [Fact]
    public void A_good_cook_does_not_hide_that_the_game_could_not_read_it()
    {
        var (content, files) = Items();
        files["items/axe.json"] = "{ \"id\": \"axe\", \"power\": \"lots\" }";
        content.Data.Reload(TextWriter.Null);

        content.Data.Live.HeardCook("Cooked. 1 cooked, 3 from cache, in 0.1 s.");

        Assert.True(content.Data.Live.Failing);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void What_the_cook_writes_is_heard()
    {
        // Without such a tool, dotnet says so and ends.
        string missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dll");
        var heard = new System.Collections.Concurrent.ConcurrentQueue<string>();

        using var cook = new CookProcess(new DevSettings([], missing, "desktop"), "out", heard.Enqueue);

        LiveReloadTests.WaitFor(() => heard.Any(line => line.Contains(Path.GetFileName(missing))));
    }
}
