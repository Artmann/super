using System.Security.Cryptography;
using System.Text;
using Super.Testing;

namespace Super.Tests;

/// <summary>Objects come from the game's sources, in order, checked against their hash, and a game can wait for them.</summary>
public sealed class ContentSourcesTests : TempFolders
{
    private static string HashOf(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>Puts the bytes in the folder where a source looks for them, and gives their hash.</summary>
    private static string Put(string folder, byte[] bytes)
    {
        string hash = HashOf(bytes);
        string path = Path.Combine(folder, ContentManifest.ObjectPath(hash));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return hash;
    }

    /// <summary>A source that gives what a test says, and counts how often it was asked.</summary>
    private sealed class Scripted(Func<string, byte[]?> read) : IContentSource
    {
        public int Reads { get; private set; }

        public ValueTask<byte[]?> Read(string hash, CancellationToken cancellation)
        {
            Reads++;
            return ValueTask.FromResult(read(hash));
        }
    }

    /// <summary>A source whose objects arrive only once a test lets them.</summary>
    private sealed class Gated(string folder) : IContentSource
    {
        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<byte[]?> Read(string hash, CancellationToken cancellation)
        {
            await Gate.Task;
            return await new FolderSource(folder).Read(hash, cancellation);
        }
    }

    /// <summary>Cooks one data file, then moves its objects out of the cooked folder into a folder of their own.</summary>
    private (string Cooked, string Served, string Hash) CookedAndServed(string text = "{ \"id\": \"axe\", \"power\": 3 }")
    {
        string root = Temp();
        string cooked = Temp();
        string served = Temp();
        File.WriteAllText(Path.Combine(root, "axe.json"), text);
        string hash = CookedTemp.Cook(root, cooked).HashOf("axe.json");
        Directory.Move(Path.Combine(cooked, "objects"), Path.Combine(served, "objects"));
        return (cooked, served, hash);
    }

    [Fact]
    public async Task A_folder_source_reads_an_object_by_its_hash_and_has_nothing_for_one_it_lacks()
    {
        string folder = Temp();
        byte[] bytes = Encoding.UTF8.GetBytes("crate");
        string hash = Put(folder, bytes);
        var source = new FolderSource(folder);

        Assert.Equal(bytes, await source.Read(hash, CancellationToken.None));
        Assert.Null(await source.Read(HashOf(Encoding.UTF8.GetBytes("barrel")), CancellationToken.None));
    }

    [Fact]
    public async Task Only_a_keeping_folder_keeps_what_arrives()
    {
        string kept = Temp();
        string plain = Temp();
        byte[] bytes = Encoding.UTF8.GetBytes("crate");
        string hash = HashOf(bytes);

        await new FolderSource(kept, keeps: true).Arrived(hash, bytes, CancellationToken.None);
        await new FolderSource(plain).Arrived(hash, bytes, CancellationToken.None);

        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(kept, ContentManifest.ObjectPath(hash))));
        Assert.Empty(Directory.EnumerateFileSystemEntries(plain));
    }

    [Fact]
    public async Task Sources_are_tried_in_order_and_the_first_that_has_the_object_gives_it()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("crate");
        var empty = new Scripted(_ => null);
        var first = new Scripted(_ => bytes);
        var second = new Scripted(_ => bytes);
        var arrivals = new ObjectArrivals([empty, first, second]);

        Assert.Equal(bytes, await arrivals.Fetch(HashOf(bytes)));
        Assert.Equal((1, 1, 0), (empty.Reads, first.Reads, second.Reads));
    }

    [Fact]
    public async Task A_source_that_lists_what_it_holds_is_asked_only_for_those_objects()
    {
        byte[] crate = Encoding.UTF8.GetBytes("crate");
        byte[] barrel = Encoding.UTF8.GetBytes("barrel");
        var page = new Scripted(_ => null);
        var bundle = new Scripted(hash => hash == HashOf(barrel) ? barrel : null);
        var arrivals = new ObjectArrivals([page]);
        arrivals.List(page, [HashOf(crate)]);
        arrivals.Add(bundle, [HashOf(barrel)]);

        Assert.Equal(barrel, await arrivals.Fetch(HashOf(barrel)));
        await Assert.ThrowsAsync<ContentException>(() => arrivals.Fetch(HashOf(crate)));

        Assert.Equal((1, 1), (page.Reads, bundle.Reads));
    }

    [Fact]
    public async Task Bytes_that_dont_match_their_hash_are_refused_and_the_next_source_gives_them()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("crate");
        string folder = Temp();
        string hash = Put(folder, bytes);
        var arrivals = new ObjectArrivals([new Scripted(_ => Encoding.UTF8.GetBytes("tampered")), new FolderSource(folder)]);

        Assert.Equal(bytes, await arrivals.Fetch(hash));
        Assert.True(arrivals.TryArrived(hash, out var arrived));
        Assert.Equal(bytes, arrived);
    }

    [Fact]
    public async Task An_object_no_source_gives_fails_with_why_each_one_didnt()
    {
        string hash = HashOf(Encoding.UTF8.GetBytes("crate"));
        var arrivals = new ObjectArrivals([
            new Scripted(_ => throw new IOException("The network is down.")),
            new Scripted(_ => Encoding.UTF8.GetBytes("tampered")),
            new Scripted(_ => null),
        ]);

        var problem = await Assert.ThrowsAsync<ContentException>(() => arrivals.Fetch(hash));

        Assert.Equal(
            $"The object {hash} didn't arrive: Scripted failed: The network is down. Scripted gave bytes that don't match the hash, so they were refused.",
            problem.Message);
        Assert.False(arrivals.TryArrived(hash, out _));
    }

    [Fact]
    public async Task An_object_no_source_has_says_so()
    {
        string hash = HashOf(Encoding.UTF8.GetBytes("crate"));
        var arrivals = new ObjectArrivals([new FolderSource(Temp())]);

        var problem = await Assert.ThrowsAsync<ContentException>(() => arrivals.Fetch(hash));

        Assert.Equal($"The object {hash} didn't arrive: no content source has it", problem.Message);
    }

    [Fact]
    public async Task A_failed_fetch_stays_failed_until_retried()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("crate");
        bool down = true;
        var source = new Scripted(_ => down ? throw new IOException("The network is down.") : bytes);
        var arrivals = new ObjectArrivals([source]);
        string hash = HashOf(bytes);

        await Assert.ThrowsAsync<ContentException>(() => arrivals.Fetch(hash));
        await Assert.ThrowsAsync<ContentException>(() => arrivals.Fetch(hash));
        Assert.Equal(1, source.Reads);

        down = false;
        arrivals.Retry();

        Assert.Equal(bytes, await arrivals.Fetch(hash));
        Assert.Equal(2, source.Reads);
    }

    [Fact]
    public async Task What_arrives_from_one_source_is_kept_by_the_others()
    {
        string cache = Temp();
        string server = Temp();
        byte[] bytes = Encoding.UTF8.GetBytes("crate");
        string hash = Put(server, bytes);
        var arrivals = new ObjectArrivals([new FolderSource(cache, keeps: true), new FolderSource(server)]);

        await arrivals.Fetch(hash);

        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(cache, ContentManifest.ObjectPath(hash))));
    }

    [Fact]
    public void A_cooked_folder_reads_what_it_doesnt_hold_from_its_sources()
    {
        var (cooked, served, _) = CookedAndServed();
        var content = new Content(new CookedFolder(cooked, [new FolderSource(served)]));

        Assert.Equal("{ \"id\": \"axe\", \"power\": 3 }", Encoding.UTF8.GetString(content.Store.Files.Read("axe.json")));
    }

    [Fact]
    public async Task Where_it_cant_wait_a_read_before_the_object_arrives_throws_and_one_after_reads_it()
    {
        var (cooked, served, _) = CookedAndServed();
        var source = new Gated(served);
        var folder = new CookedFolder(cooked, [source]) { Objects = { WaitsForObjects = false } };

        var notHere = Assert.Throws<ObjectNotHereException>(() => folder.Read("axe.json"));
        Assert.Equal(
            "axe.json hasn't arrived yet, and a browser can't wait for it here. List it in the project's <SuperPageContent> items, which go in the page, or wait for content.Fetch(\"axe.json\") before reading it.",
            notHere.Message);
        Assert.False(notHere.Arrival.IsCompleted);

        source.Gate.SetResult();
        await notHere.Arrival;

        Assert.Equal("{ \"id\": \"axe\", \"power\": 3 }", Encoding.UTF8.GetString(folder.Read("axe.json")));
    }

    [Fact]
    public async Task A_fetch_is_done_on_the_first_tick_after_its_objects_arrive()
    {
        var (cooked, served, hash) = CookedAndServed();
        var source = new Gated(served);
        var folder = new CookedFolder(cooked, [source]) { Objects = { WaitsForObjects = false } };
        var content = new Content(folder);

        var fetch = content.Fetch("axe.json");
        source.Gate.SetResult();
        await folder.Objects.Arrivals!.Fetch(hash);
        Assert.False(fetch.IsCompleted);

        content.Store.Waits.Settle();

        Assert.True(fetch.IsCompletedSuccessfully);
        Assert.Equal("{ \"id\": \"axe\", \"power\": 3 }", Encoding.UTF8.GetString(folder.Read("axe.json")));
    }

    [Fact]
    public async Task A_fetch_that_cant_arrive_fails_on_the_next_tick()
    {
        var (cooked, _, hash) = CookedAndServed();
        var folder = new CookedFolder(cooked, [new FolderSource(Temp())]) { Objects = { WaitsForObjects = false } };
        var content = new Content(folder);

        var fetch = content.Fetch("axe.json");
        await Assert.ThrowsAsync<ContentException>(() => folder.Objects.Arrivals!.Fetch(hash));
        content.Store.Waits.Settle();

        var problem = await Assert.ThrowsAsync<ContentException>(() => fetch);
        Assert.Equal($"The object {hash} didn't arrive: no content source has it", problem.Message);
    }

    [Fact]
    public void Fetching_a_name_that_isnt_in_the_content_explains()
    {
        var (cooked, served, _) = CookedAndServed();
        var content = new Content(new CookedFolder(cooked, [new FolderSource(served)]));

        // Thrown as it's asked, not through the task.
        Action fetch = () => content.Fetch("Axe.json");
        var problem = Assert.Throws<ContentException>(fetch);

        Assert.Equal("Axe.json isn't in the cooked content. Check the name, including its case and extension.", problem.Message);
    }

    [Fact]
    public void Content_already_beside_the_game_is_fetched_at_once()
    {
        string root = Temp();
        File.WriteAllText(Path.Combine(root, "axe.json"), "{}");
        var folder = CookedTemp.Cook(root, Temp());
        var content = new Content(new CookedFolder(folder.Folder, [new Scripted(_ => throw new InvalidOperationException("Not asked."))]));

        Assert.True(content.Fetch("axe.json").IsCompletedSuccessfully);
    }

    /// <summary>
    /// A loader as a browser runs one, with each item's work run as it uploads, whose items need an object that arrives
    /// when the test says, and fails when it says.
    /// </summary>
    private sealed class Waiting
    {
        public Content Content { get; }

        public ContentLoader<string> Loader { get; }

        public Dictionary<string, TaskCompletionSource> Arrivals { get; } = [];

        public Waiting()
        {
            var files = new MemoryContent();
            files.AddModel("rock.glb");
            files.AddModel("tree.glb");
            Content = new Content(files) { Store = { Loading = { Streaming = true } } };
            Loader = new ContentLoader<string>(
                "cube",
                item =>
                {
                    string name = (string)item;
                    if (Arrivals.TryGetValue(name, out var arrival) && !arrival.Task.IsCompletedSuccessfully)
                    {
                        throw new ObjectNotHereException(name, arrival.Task);
                    }

                    return name;
                },
                (prepared, _) => (string)prepared)
            {
                Start = ContentLoader<string>.OnMainThread,
            };
        }

        public int Away(string name)
        {
            Arrivals[name] = new TaskCompletionSource();
            return Content.Model(name).Index;
        }
    }

    [Fact]
    public void An_item_waits_for_its_object_without_holding_up_the_rest_and_loads_once_it_arrives()
    {
        var waiting = new Waiting();
        int rock = waiting.Away("rock.glb");
        int tree = waiting.Content.Model("tree.glb").Index;

        waiting.Loader.Update(waiting.Content);

        Assert.Null(waiting.Loader.Get(rock, waiting.Content));
        Assert.Equal("tree.glb", waiting.Loader.Get(tree, waiting.Content));
        Assert.False(waiting.Content.IsLoaded);

        waiting.Arrivals["rock.glb"].SetResult();
        waiting.Loader.Update(waiting.Content);

        Assert.Equal("rock.glb", waiting.Loader.Get(rock, waiting.Content));
        Assert.True(waiting.Content.IsLoaded);
    }

    [Fact]
    public void An_item_whose_object_cant_arrive_fails_until_the_game_retries()
    {
        var waiting = new Waiting();
        int rock = waiting.Away("rock.glb");
        waiting.Loader.Update(waiting.Content);
        waiting.Arrivals["rock.glb"].SetException(new ContentException(["The server is down."]));

        waiting.Loader.Update(waiting.Content);

        Assert.Equal(["rock.glb failed to load: The server is down."], waiting.Content.Failed);
        Assert.Null(waiting.Loader.Get(rock, waiting.Content));
        Assert.False(waiting.Content.IsLoaded);

        waiting.Arrivals.Remove("rock.glb");
        waiting.Content.Retry();
        waiting.Loader.Update(waiting.Content);

        Assert.Empty(waiting.Content.Failed);
        Assert.Equal("rock.glb", waiting.Loader.Get(rock, waiting.Content));
        Assert.True(waiting.Content.IsLoaded);
    }

    [Fact]
    public void Ready_is_done_on_the_first_tick_once_everything_named_has_loaded()
    {
        var waiting = new Waiting();
        waiting.Away("rock.glb");
        var ready = waiting.Content.Ready();
        waiting.Loader.Update(waiting.Content);
        waiting.Content.Store.Waits.Settle();
        Assert.False(ready.IsCompleted);

        waiting.Arrivals["rock.glb"].SetResult();
        waiting.Loader.Update(waiting.Content);
        Assert.False(ready.IsCompleted);
        waiting.Content.Store.Waits.Settle();

        Assert.True(ready.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Ready_fails_with_what_failed()
    {
        var waiting = new Waiting();
        waiting.Away("rock.glb");
        var ready = waiting.Content.Ready();
        waiting.Loader.Update(waiting.Content);
        waiting.Arrivals["rock.glb"].SetException(new ContentException(["The server is down."]));
        waiting.Loader.Update(waiting.Content);

        waiting.Content.Store.Waits.Settle();

        var problem = await Assert.ThrowsAsync<ContentException>(() => ready);
        Assert.Equal("rock.glb failed to load: The server is down.", problem.Message);
    }

    [Fact]
    public async Task Ready_ends_when_it_is_cancelled()
    {
        var waiting = new Waiting();
        waiting.Away("rock.glb");
        using var cancellation = new CancellationTokenSource();
        var ready = waiting.Content.Ready(cancellation.Token);

        cancellation.Cancel();
        waiting.Content.Store.Waits.Settle();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ready);
        Assert.True(ready.IsCanceled);
    }

    private sealed class Named(Content content) : IGame
    {
        public Content Content => content;

        public void Load() => content.Model("rock.glb");

        public void Update(GameTime time)
        {
        }

        public void Draw(View view)
        {
        }
    }

    [Fact]
    public void A_tick_finishes_the_waits_that_are_over_before_the_game_updates()
    {
        var files = new MemoryContent();
        files.AddModel("rock.glb");
        using var run = HeadlessGame.Create<Named>(1, services => services.AddContentFiles(files));
        run.HoldLoading();
        var ready = run.Game.Content.Ready();
        run.FinishLoading();
        Assert.False(ready.IsCompleted);

        run.Ticks(1);

        Assert.True(ready.IsCompletedSuccessfully);
    }
}
