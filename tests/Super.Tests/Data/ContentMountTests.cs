using System.Text;
using Super.Testing;

namespace Super.Tests;

/// <summary>A game mounts a bundle of cooked content while it runs, and its names and records join the game's.</summary>
public sealed class ContentMountTests : TempFolders
{
    public record Item(string Id, int Power);

    /// <summary>Cooks files, each a path and its text, into a folder of their own, and gives that folder.</summary>
    private string Cooked(params (string Path, string Text)[] files)
    {
        string root = Temp();
        foreach (var (path, text) in files)
        {
            string file = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }

        string into = Temp();
        CookedTemp.Cook(root, into);
        return into;
    }

    /// <summary>The game: an axe in its own content, and its items read.</summary>
    private (Content Content, Catalog<Item> Items) Game()
    {
        var content = new Content(new CookedFolder(Cooked(("items/axe.json", """{ "id": "axe", "power": 3 }"""))));
        return (content, content.LoadAll<Item>("items"));
    }

    private static string Bundle(string folder) => Path.Combine(folder, ContentManifest.FileName);

    /// <summary>Rewrites the bundle's manifest with another target and formats.</summary>
    private static void Restamp(string folder, string target, string formats)
    {
        var manifest = ContentManifest.Parse(File.ReadAllBytes(Bundle(folder)), "bundle");
        File.WriteAllBytes(Bundle(folder), new ContentManifest(target, manifest.Assets, manifest.Objects, formats).Serialize());
    }

    /// <summary>Mounts, lets the mount's work end, and finishes it as a tick would.</summary>
    private static async Task<Task> Mounted(Content content, string address)
    {
        var mount = content.Mount(address);
        await WhenReady(content, mount);
        return mount;
    }

    private static async Task WhenReady(Content content, Task mount)
    {
        for (int tries = 0; tries < 500 && !mount.IsCompleted; tries++)
        {
            content.Store.Waits.Settle();
            if (!mount.IsCompleted)
            {
                await Task.Delay(10);
            }
        }

        Assert.True(mount.IsCompleted, "The mount didn't finish.");
    }

    [Fact]
    public async Task A_mounted_bundles_records_join_the_catalog_the_game_already_holds()
    {
        var (content, items) = Game();
        string bundle = Cooked(("items/sword.json", """{ "id": "sword", "power": 7 }"""));

        await await Mounted(content, bundle);

        Assert.Equal(["axe", "sword"], items.Select(item => item.Id).Order());
        Assert.Equal(7, items["sword"].Power);
        Assert.Equal(ContentKind.Data, content.Store.Files.KindOf("items/sword.json"));
    }

    [Fact]
    public async Task A_bundle_is_read_from_its_own_folder_and_not_copied_beside_the_game()
    {
        var (content, items) = Game();
        string bundle = Cooked(("items/sword.json", """{ "id": "sword", "power": 7 }"""));
        string game = ((CookedFolder)content.Store.Files).Folder;

        await await Mounted(content, Bundle(bundle));

        Assert.Equal(7, items["sword"].Power);
        Assert.False(File.Exists(Path.Combine(game, ContentManifest.ObjectPath(content.Store.Files.HashOf("items/sword.json")))));
    }

    [Fact]
    public async Task A_mount_ends_on_a_tick_not_on_the_thread_that_fetched()
    {
        var (content, items) = Game();
        string bundle = Cooked(("items/sword.json", """{ "id": "sword", "power": 7 }"""));
        string sword = ContentManifest.Parse(File.ReadAllBytes(Bundle(bundle)), "bundle").Assets["items/sword.json"].Hash;
        var objects = ((CookedFolder)content.Store.Files).Objects;
        var mount = content.Mount(bundle);

        // The sword's object arrives, which doesn't end the mount by itself.
        for (int tries = 0; tries < 500 && !(objects.Arrivals?.TryArrived(sword, out _) ?? false); tries++)
        {
            await Task.Delay(10);
        }

        Assert.True(objects.Arrivals!.TryArrived(sword, out _));
        Assert.False(mount.IsCompleted);
        Assert.Null(content.Store.Files.KindOf("items/sword.json"));
        Assert.Single(items);

        await WhenReady(content, mount);
        Assert.True(mount.IsCompletedSuccessfully);
        Assert.Equal(2, items.Count);
    }

    [Fact]
    public async Task A_name_that_already_holds_something_else_refuses_the_whole_bundle()
    {
        var (content, items) = Game();
        string bundle = Cooked(
            ("items/axe.json", """{ "id": "axe", "power": 99 }"""),
            ("items/sword.json", """{ "id": "sword", "power": 7 }"""));

        var mount = await Mounted(content, bundle);

        var problem = await Assert.ThrowsAsync<ContentException>(() => mount);
        Assert.Equal(
            "The content can't be mounted, as these names already hold something else: items/axe.json. Give the bundle's content a folder of its own, such as the bundle's name.",
            problem.Message);
        Assert.Null(content.Store.Files.KindOf("items/sword.json"));
        Assert.Equal(3, items["axe"].Power);
        Assert.Single(items);
    }

    [Fact]
    public async Task A_name_the_bundle_shares_for_the_same_object_is_fine()
    {
        var (content, items) = Game();
        string bundle = Cooked(
            ("items/axe.json", """{ "id": "axe", "power": 3 }"""),
            ("items/sword.json", """{ "id": "sword", "power": 7 }"""));

        await await Mounted(content, bundle);

        Assert.Equal(2, items.Count);
    }

    [Fact]
    public async Task A_bundle_whose_records_dont_read_adds_nothing()
    {
        var (content, items) = Game();
        string bundle = Cooked(
            ("items/sword.json", """{ "id": "sword", "power": "lots" }"""),
            ("items/shield.json", """{ "id": "shield", "power": 2 }"""));

        var mount = await Mounted(content, bundle);

        var problem = await Assert.ThrowsAsync<ContentException>(() => mount);
        Assert.Contains("items/sword.json", problem.Message);
        Assert.Null(content.Store.Files.KindOf("items/shield.json"));
        Assert.Equal(["axe"], items.Select(item => item.Id));
    }

    [Fact]
    public async Task A_bundle_cooked_for_another_target_is_refused_with_what_to_do()
    {
        var (content, _) = Game();
        string bundle = Cooked(("items/sword.json", """{ "id": "sword", "power": 7 }"""));
        Restamp(bundle, "web", ContentFormats.Current);

        var mount = await Mounted(content, bundle);

        var problem = await Assert.ThrowsAsync<ContentException>(() => mount);
        Assert.Equal(
            $"{Bundle(bundle)} was cooked for web, but this game reads content cooked for desktop. Cook the bundle with --target desktop.",
            problem.Message);
        Assert.Null(content.Store.Files.KindOf("items/sword.json"));
    }

    [Fact]
    public async Task A_bundle_cooked_in_other_formats_is_refused_with_what_to_do()
    {
        var (content, _) = Game();
        string bundle = Cooked(("items/sword.json", """{ "id": "sword", "power": 7 }"""));
        Restamp(bundle, "desktop", "model 1");

        var mount = await Mounted(content, bundle);

        var problem = await Assert.ThrowsAsync<ContentException>(() => mount);
        Assert.Equal(
            $"{Bundle(bundle)} was cooked in the formats model 1, but this game reads {ContentFormats.Current}. Cook the bundle with the version of Super the game uses.",
            problem.Message);
    }

    [Fact]
    public async Task A_bundle_that_doesnt_say_its_formats_is_refused()
    {
        var (content, _) = Game();
        string bundle = Cooked(("items/sword.json", """{ "id": "sword", "power": 7 }"""));
        Restamp(bundle, "desktop", "");

        var mount = await Mounted(content, bundle);

        var problem = await Assert.ThrowsAsync<ContentException>(() => mount);
        Assert.StartsWith($"{Bundle(bundle)} doesn't say which formats it was cooked in, but this game reads", problem.Message);
    }

    [Fact]
    public async Task A_folder_without_a_manifest_says_there_is_nothing_to_mount()
    {
        var (content, _) = Game();
        string empty = Temp();

        var mount = await Mounted(content, empty);

        var problem = await Assert.ThrowsAsync<ContentException>(() => mount);
        Assert.Equal($"{Bundle(empty)} has no content.manifest, so there's nothing to mount.", problem.Message);
    }

    [Fact]
    public async Task A_bundles_objects_arrive_before_it_lands_where_a_read_cant_wait()
    {
        var folder = new CookedFolder(Cooked(("items/axe.json", """{ "id": "axe", "power": 3 }""")))
        {
            Objects = { WaitsForObjects = false },
        };
        var content = new Content(folder);
        var items = content.LoadAll<Item>("items");
        string bundle = Cooked(("items/sword.json", """{ "id": "sword", "power": 7 }"""));

        await await Mounted(content, bundle);

        Assert.Equal(7, items["sword"].Power);
    }

    [Fact]
    public async Task Reading_the_games_own_manifest_again_keeps_what_was_mounted()
    {
        var (content, _) = Game();
        string bundle = Cooked(("items/sword.json", """{ "id": "sword", "power": 7 }"""));
        await await Mounted(content, bundle);

        content.Store.Files.Refresh();

        Assert.Equal(ContentKind.Data, content.Store.Files.KindOf("items/sword.json"));
    }

    [Fact]
    public async Task A_catalog_read_after_the_mount_holds_the_bundles_records()
    {
        var content = new Content(new CookedFolder(Cooked(("items/axe.json", """{ "id": "axe", "power": 3 }"""))));
        string bundle = Cooked(("spells/fire.json", """{ "id": "fire", "power": 9 }"""));

        await await Mounted(content, bundle);

        Assert.Equal(9, content.LoadAll<Item>("spells")["fire"].Power);
    }

    [Fact]
    public async Task A_cancelled_mount_adds_nothing()
    {
        var (content, items) = Game();
        var source = new ManifestOnTheWay();
        using var cancellation = new CancellationTokenSource();
        var mount = content.Mount(source, cancellation.Token);

        await source.Asked.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cancellation.Cancel();
        await WhenReady(content, mount);

        Assert.True(mount.IsCanceled);
        Assert.Single(items);
        Assert.Null(((CookedFolder)content.Store.Files).Objects.Arrivals);
    }

    /// <summary>A source whose manifest is on its way until the ask is cancelled. It reads no files, so nothing is left open.</summary>
    private sealed class ManifestOnTheWay : IContentSource
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<byte[]?> Manifest(CancellationToken cancellation)
        {
            Asked.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellation);
            return null;
        }

        public ValueTask<byte[]?> Read(string hash, CancellationToken cancellation) => ValueTask.FromResult<byte[]?>(null);
    }

    [Fact]
    public void Content_that_isnt_a_cooked_folder_cant_mount()
    {
        var content = new Content(new MemoryContent());

        var problem = Assert.Throws<InvalidOperationException>(() => { _ = content.Mount("bundle"); });

        Assert.Equal("Only content read from a cooked folder can mount more, and this game's comes from MemoryContent.", problem.Message);
    }

    [Theory]
    [InlineData("https://cdn.example.com/winter", "https://cdn.example.com/winter/")]
    [InlineData("http://localhost:8000/winter/content.manifest", "http://localhost:8000/winter/")]
    [InlineData("HTTPS://cdn.example.com/winter/", "HTTPS://cdn.example.com/winter/")]
    public void An_http_address_mounts_from_a_server(string address, string served)
    {
        var source = Assert.IsType<HttpSource>(ContentMounting.SourceAt(address));

        Assert.Equal(served, source.Address);
    }

    [Fact]
    public void Any_other_address_mounts_from_a_folder_and_may_name_the_manifest()
    {
        string folder = Temp();

        var bare = Assert.IsType<FolderSource>(ContentMounting.SourceAt(folder));
        var named = Assert.IsType<FolderSource>(ContentMounting.SourceAt(Path.Combine(folder, ContentManifest.FileName)));

        Assert.Equal(Path.GetFullPath(folder), bare.Folder.TrimEnd(Path.DirectorySeparatorChar));
        Assert.Equal(bare.Folder.TrimEnd(Path.DirectorySeparatorChar), named.Folder.TrimEnd(Path.DirectorySeparatorChar));
    }

    [Fact]
    public void A_relative_folder_is_beside_the_program_not_the_working_folder()
    {
        var source = Assert.IsType<FolderSource>(ContentMounting.SourceAt("bundles/winter"));

        Assert.Equal(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "bundles", "winter")), source.Folder);
    }

    [Fact]
    public async Task A_source_added_later_is_tried_after_the_others_and_brings_what_failed_before()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("crate");
        string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        string folder = Temp();
        string path = Path.Combine(folder, ContentManifest.ObjectPath(hash));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        var arrivals = new ObjectArrivals([new FolderSource(Temp())]);
        await Assert.ThrowsAsync<ContentException>(() => arrivals.Fetch(hash));

        arrivals.Add(new FolderSource(folder), [hash]);

        Assert.Equal(bytes, await arrivals.Fetch(hash));
        Assert.Equal(2, arrivals.Sources.Count);
    }
}
