using System.Security.Cryptography;

namespace Super.Tests.Reloading;

/// <summary>Listens to real files and to the runtime's updates, which every game in the process hears.</summary>
[Collection(Name)]
[Trait("Speed", "Slow")]
public class SourceWatchTests : TempFolders
{
    public const string Name = "Watching source files";

    private readonly SourceSaves _saves = new();
    private readonly string _file;
    private readonly SourceDocument _built;

    public SourceWatchTests()
    {
        string folder = Temp();
        File.WriteAllText(Path.Combine(folder, "Game.csproj"), "");
        _file = Path.Combine(folder, "Player.cs");
        File.WriteAllText(_file, "class Player { }");
        _built = new SourceDocument(_file, HashAlgorithmName.SHA256, SHA256.HashData(File.ReadAllBytes(_file)));
    }

    [Fact]
    public async Task A_save_waits_until_the_runtime_applied_an_update()
    {
        using var watch = await Start();
        File.WriteAllText(_file, "class Player { int A; }");
        LiveReloadTests.WaitFor(() => _saves.Pending?.Newest == "Player.cs");

        HotReload.UpdateApplication(null);

        Assert.Null(_saves.Pending);
        Assert.NotEqual(0, _saves.AppliedAt);
    }

    [Fact]
    public async Task A_new_and_a_renamed_file_are_heard()
    {
        using var watch = await Start();
        File.WriteAllText(_file + ".new.cs", "class Boss { }");
        LiveReloadTests.WaitFor(() => _saves.Pending is { Count: 1 });

        // The old name is gone and the new one is there, so both wait.
        File.Move(_file, Path.Combine(Path.GetDirectoryName(_file)!, "Hero.cs"));
        LiveReloadTests.WaitFor(() => _saves.Pending is { Count: 3 });
    }

    [Fact]
    public async Task A_file_in_use_is_read_once_it_is_free()
    {
        using var watch = await Start();
        using (var writing = new FileStream(_file, FileMode.Open, FileAccess.Write, FileShare.None))
        {
            writing.Write("class Hero { int A; }"u8);
            writing.Flush(flushToDisk: true);

            // Long enough for a first read to find it in use, which only Windows refuses.
            await Task.Delay(300);
        }

        LiveReloadTests.WaitFor(() => _saves.Pending?.Newest == "Player.cs");
    }

    [Fact]
    public async Task A_stopped_watch_hears_no_more_updates()
    {
        (await Start()).Dispose();

        HotReload.UpdateApplication(null);

        Assert.Equal(0, _saves.AppliedAt);
    }

    [Fact]
    public async Task Sources_that_cannot_be_listed_are_said_and_never_ready()
    {
        var said = new List<string>();
        using var watch = new SourceWatch(_saves, () => throw new IOException("no room"), said.Add);
        await watch.Started;

        Assert.Equal(["Can't tell whether saved code is in the game: no room"], said);
        Assert.False(_saves.Ready);
    }

    private async Task<SourceWatch> Start()
    {
        var watch = new SourceWatch(_saves, () => [_built], Assert.Fail);
        await watch.Started;
        Assert.True(_saves.Ready);
        return watch;
    }
}

[CollectionDefinition(SourceWatchTests.Name, DisableParallelization = true)]
public class SourceWatchCollection;
