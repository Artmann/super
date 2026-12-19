using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Super.Cook;

namespace Super.Tests;

/// <summary>A packed publish holds the objects in a few pack files, and a game reads each object out of them.</summary>
public sealed class ContentPacksTests : TempFolders
{
    /// <summary>Bytes deflate makes much smaller.</summary>
    private static byte[] Shrinks(int length, byte value) => [.. Enumerable.Repeat(value, length)];

    /// <summary>Bytes deflate can't make smaller.</summary>
    private static byte[] Noise(int length, int seed)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    private static string Put(FolderStore store, byte[] bytes)
    {
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        store.Put(hash, bytes);
        return hash;
    }

    /// <summary>Cooked content with the given data files, and a shared object no asset names.</summary>
    private string Cooked(byte[] shared, params (string Name, byte[] Bytes)[] files)
    {
        string cooked = Temp();
        var store = new FolderStore(cooked);
        var assets = files.ToDictionary(file => file.Name, file => new ManifestEntry(ContentKind.Data, Put(store, file.Bytes), file.Bytes.Length), StringComparer.Ordinal);
        store.Commit(new ContentManifest("desktop", assets, [Put(store, shared)]));
        return cooked;
    }

    private static List<FileInfo> PacksIn(string folder) =>
        [.. new DirectoryInfo(Path.Combine(folder, "packs")).EnumerateFiles("*.pack").OrderBy(file => file.Name, StringComparer.Ordinal)];

    [Fact]
    public void A_packed_folder_reads_each_object_as_the_cooked_folder_does()
    {
        byte[] big = Shrinks(50_000, 7);
        byte[] noise = Noise(3_000, 1);
        byte[] shared = Encoding.UTF8.GetBytes("shared between models");
        string cooked = Cooked(shared, ("a/big.json", big), ("b/noise.json", noise), ("c/empty.json", []));
        string published = Temp();

        var result = ContentPublish.Copy(cooked, published, new PublishOptions { PackSize = PublishOptions.DefaultPackSize });

        var folder = new CookedFolder(published);
        Assert.Equal(big, folder.Read("a/big.json"));
        Assert.Equal(noise, folder.Read("b/noise.json"));
        Assert.Empty(folder.Read("c/empty.json"));
        using (var stream = folder.OpenObject(Convert.ToHexStringLower(SHA256.HashData(shared))))
        {
            var read = new MemoryStream();
            stream.CopyTo(read);
            Assert.Equal(shared, read.ToArray());
        }

        Assert.False(Directory.Exists(Path.Combine(published, "objects")));
        var pack = Assert.Single(PacksIn(published));
        Assert.Equal((4, 53_000L + shared.Length, 1, pack.Length), (result.Objects, result.Bytes, result.Packs, result.PackedBytes));
    }

    [Fact]
    public void An_object_is_deflated_only_when_that_makes_it_smaller()
    {
        byte[] big = Shrinks(50_000, 7);
        byte[] noise = Noise(3_000, 1);
        string cooked = Cooked([1], ("big.json", big), ("noise.json", noise));
        string published = Temp();

        ContentPublish.Copy(cooked, published, new PublishOptions { PackSize = PublishOptions.DefaultPackSize });

        var index = FolderPacks.In(published)!.Index;
        var packedBig = index.Objects[Convert.ToHexStringLower(SHA256.HashData(big))];
        var packedNoise = index.Objects[Convert.ToHexStringLower(SHA256.HashData(noise))];
        Assert.True(packedBig.Stored < 1_000, $"50,000 equal bytes were stored as {packedBig.Stored}.");
        Assert.Equal(50_000, packedBig.Size);
        Assert.Equal((3_000, 3_000), (packedNoise.Stored, packedNoise.Size));
        Assert.Equal(packedBig.Stored + 3_000 + 1, Assert.Single(PacksIn(published)).Length);
    }

    [Fact]
    public void A_new_pack_starts_when_the_next_object_would_take_one_over_the_size()
    {
        string cooked = Cooked(Noise(10, 9), ("a.json", Noise(600, 1)), ("b.json", Noise(600, 2)), ("c.json", Noise(300, 3)), ("d.json", Noise(2_000, 4)));
        string published = Temp();

        var result = ContentPublish.Copy(cooked, published, new PublishOptions { PackSize = 1_000 });

        // a alone, since b would take it over; b and c; d alone, bigger than a pack may be; then the shared object.
        Assert.Equal(new long[] { 10, 600, 900, 2_000 }, PacksIn(published).Select(pack => pack.Length).Order());
        Assert.Equal(4, result.Packs);
        var folder = new CookedFolder(published);
        Assert.Equal(Noise(300, 3), folder.Read("c.json"));
        Assert.Equal(Noise(2_000, 4), folder.Read("d.json"));
    }

    [Fact]
    public void The_same_content_packs_to_the_same_files()
    {
        string cooked = Cooked(Noise(10, 9), ("a.json", Shrinks(5_000, 1)), ("b.json", Noise(600, 2)));
        string first = Temp();
        string second = Temp();

        ContentPublish.Copy(cooked, first, new PublishOptions { PackSize = 1_000 });
        ContentPublish.Copy(cooked, second, new PublishOptions { PackSize = 1_000 });

        Assert.Equal(PacksIn(first).Select(pack => pack.Name), PacksIn(second).Select(pack => pack.Name));
        Assert.Equal(File.ReadAllBytes(Path.Combine(first, PackIndex.FileName)), File.ReadAllBytes(Path.Combine(second, PackIndex.FileName)));
    }

    [Fact]
    public void A_pack_is_named_by_the_hash_of_its_bytes()
    {
        string cooked = Cooked(Noise(10, 9), ("a.json", Shrinks(5_000, 1)));
        string published = Temp();

        ContentPublish.Copy(cooked, published, new PublishOptions { PackSize = PublishOptions.DefaultPackSize });

        var pack = Assert.Single(PacksIn(published));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(pack.FullName)))[..32] + ".pack", pack.Name);
    }

    [Fact]
    public void A_packed_publish_replaces_a_publish_of_files_and_the_other_way_round()
    {
        byte[] bytes = Shrinks(5_000, 1);
        string cooked = Cooked([1], ("a.json", bytes));
        string published = Temp();
        ContentPublish.Copy(cooked, published);
        Assert.True(Directory.Exists(Path.Combine(published, "objects")));

        ContentPublish.Copy(cooked, published, new PublishOptions { PackSize = PublishOptions.DefaultPackSize });

        Assert.False(Directory.Exists(Path.Combine(published, "objects")));
        Assert.Equal(bytes, new CookedFolder(published).Read("a.json"));

        ContentPublish.Copy(cooked, published);

        Assert.False(Directory.Exists(Path.Combine(published, "packs")));
        Assert.False(File.Exists(Path.Combine(published, PackIndex.FileName)));
        Assert.Equal(bytes, new CookedFolder(published).Read("a.json"));
    }

    [Fact]
    public void A_packed_publish_refuses_a_folder_missing_an_object_its_manifest_names()
    {
        byte[] bytes = Shrinks(100, 1);
        string cooked = Cooked([1], ("a.json", bytes));
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        File.Delete(Path.Combine(cooked, ContentManifest.ObjectPath(hash)));

        var problem = Assert.Throws<ContentException>(() => ContentPublish.Copy(cooked, Temp(), new PublishOptions { PackSize = 1_000 }));

        Assert.Contains($"names the object {hash} but doesn't hold it", problem.Message);
    }

    [Fact]
    public void A_split_packed_publish_packs_the_page_and_the_served_objects_apart_under_one_index()
    {
        byte[] data = Shrinks(4_000, 1);
        byte[] model = Shrinks(9_000, 2);
        string cooked = Temp();
        var store = new FolderStore(cooked);
        store.Commit(new ContentManifest("web", new Dictionary<string, ManifestEntry>
        {
            ["levels/one.json"] = new(ContentKind.Data, Put(store, data), data.Length),
            ["props/crate.glb"] = new(ContentKind.Model, Put(store, model), model.Length),
        }));
        string page = Temp();
        string served = Temp();

        var result = ContentPublish.Copy(cooked, page, new PublishOptions { Served = served, PackSize = PublishOptions.DefaultPackSize });

        var packs = FolderPacks.In(page)!;
        string modelHash = Convert.ToHexStringLower(SHA256.HashData(model));
        Assert.Equal(data, new CookedFolder(page).Read("levels/one.json"));
        Assert.False(packs.Holds(modelHash));
        Assert.Equal(Assert.Single(PacksIn(served)).Name, packs.Index.Packs[packs.Index.Objects[modelHash].Pack]);
        Assert.Equal(["packs"], Directory.EnumerateFileSystemEntries(served).Select(Path.GetFileName));
        Assert.Equal((1, 4_000L, 1, 9_000L, 2), (result.Objects, result.Bytes, result.Served, result.ServedBytes, result.Packs));
    }

    [Fact]
    public async Task A_folder_source_reads_objects_out_of_packs()
    {
        byte[] bytes = Shrinks(5_000, 1);
        string cooked = Cooked([1], ("a.json", bytes));
        string published = Temp();
        ContentPublish.Copy(cooked, published, new PublishOptions { PackSize = PublishOptions.DefaultPackSize });
        var source = new FolderSource(published);

        Assert.Equal(bytes, await source.Read(Convert.ToHexStringLower(SHA256.HashData(bytes)), CancellationToken.None));
        Assert.Null(await source.Read(Convert.ToHexStringLower(SHA256.HashData([2])), CancellationToken.None));
    }

    [Fact]
    public void A_pack_cut_short_says_the_object_is_damaged()
    {
        string cooked = Cooked([1], ("a.json", Shrinks(5_000, 1)), ("z.json", Noise(500, 2)));
        string published = Temp();
        ContentPublish.Copy(cooked, published, new PublishOptions { PackSize = PublishOptions.DefaultPackSize });
        var pack = Assert.Single(PacksIn(published));
        using (var stream = pack.Open(FileMode.Open, FileAccess.Write))
        {
            stream.SetLength(pack.Length - 100);
        }

        var problem = Assert.Throws<ContentException>(() => new CookedFolder(published).Read("z.json"));

        Assert.Equal("z.json is damaged in its pack file. Publish the game again, or copy it again from where it was published.", problem.Message);
    }

    [Fact]
    public void Deflated_bytes_that_dont_inflate_say_the_object_is_damaged()
    {
        var packed = new PackedObject(0, 0, 4, 100);

        var problem = Assert.Throws<ContentException>(() => PackIndex.Unpack([0xff, 0xff, 0xff, 0xff], packed, "a.json"));

        Assert.StartsWith("a.json is damaged in its pack file.", problem.Message);
    }

    [Fact]
    public void An_index_that_isnt_one_is_refused_by_name()
    {
        string published = Temp();
        string path = Path.Combine(published, PackIndex.FileName);
        File.WriteAllText(path, "not an index at all");

        var problem = Assert.Throws<ContentException>(() => new CookedFolder(published));

        Assert.Equal($"{path} isn't a pack index this version of Super reads. Publish the game again.", problem.Message);
    }

    [Fact]
    public void An_index_cut_short_is_refused()
    {
        var index = new PackIndex(["a.pack"], new Dictionary<string, PackedObject> { [new string('a', 64)] = new(0, 0, 3, 9) });
        byte[] bytes = index.Serialize();

        var read = PackIndex.Parse(bytes, "packs.index");
        Assert.Equal(new PackedObject(0, 0, 3, 9), read.Objects[new string('a', 64)]);
        Assert.Equal(["a.pack"], read.Packs);
        var problem = Assert.Throws<ContentException>(() => PackIndex.Parse(bytes[..^5], "packs.index"));
        Assert.StartsWith("packs.index isn't a pack index", problem.Message);
    }

    [Fact]
    public void An_index_naming_a_pack_outside_the_packs_folder_is_refused()
    {
        var index = new PackIndex(["../../secrets"], new Dictionary<string, PackedObject>());

        Assert.Throws<ContentException>(() => PackIndex.Parse(index.Serialize(), "packs.index"));
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>Serves a folder until disposed, answering Range requests with the part asked for, or with the whole file when told to ignore them.</summary>
    private sealed class FolderServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly string _folder;
        private readonly bool _ranges;

        public FolderServer(string folder, bool ranges)
        {
            _folder = folder;
            _ranges = ranges;
            Address = $"http://localhost:{FreePort()}/";
            _listener.Prefixes.Add(Address);
            _listener.Start();
            _ = Task.Run(Serve);
        }

        public string Address { get; }

        public List<string> Asked { get; } = [];

        /// <summary>What an address with no file gets: a status, and a page when the server shows one.</summary>
        public (int Status, string Page) Missing { get; init; } = (404, "");

        public void Dispose() => _listener.Close();

        private async Task Serve()
        {
            while (true)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
                {
                    return;
                }

                using var response = context.Response;
                string path = Path.Combine(_folder, context.Request.Url!.AbsolutePath.TrimStart('/'));
                lock (Asked)
                {
                    Asked.Add(context.Request.Url.AbsolutePath);
                }

                if (!File.Exists(path))
                {
                    response.StatusCode = Missing.Status;
                    await response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(Missing.Page));
                    continue;
                }

                byte[] bytes = File.ReadAllBytes(path);
                if (_ranges && context.Request.Headers["Range"] is { } range)
                {
                    string[] ends = range["bytes=".Length..].Split('-');
                    int from = int.Parse(ends[0]);
                    bytes = bytes[from..(int.Parse(ends[1]) + 1)];
                    response.StatusCode = 206;
                }

                await response.OutputStream.WriteAsync(bytes);
            }
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task An_http_source_fetches_one_object_out_of_a_pack_with_a_range()
    {
        byte[] big = Shrinks(50_000, 7);
        byte[] noise = Noise(3_000, 1);
        string cooked = Cooked([1], ("big.json", big), ("noise.json", noise));
        string published = Temp();
        ContentPublish.Copy(cooked, published, new PublishOptions { PackSize = PublishOptions.DefaultPackSize });
        using var server = new FolderServer(published, ranges: true);
        var source = new HttpSource(server.Address);

        Assert.Equal(noise, await source.Read(Convert.ToHexStringLower(SHA256.HashData(noise)), CancellationToken.None));
        Assert.Equal(big, await source.Read(Convert.ToHexStringLower(SHA256.HashData(big)), CancellationToken.None));
        Assert.Null(await source.Read(Convert.ToHexStringLower(SHA256.HashData([2])), CancellationToken.None));

        // The index is asked for once, and an object the packs don't hold as a file of its own.
        string pack = "/packs/" + Assert.Single(PacksIn(published)).Name;
        string missing = "/" + ContentManifest.ObjectPath(Convert.ToHexStringLower(SHA256.HashData([2])));
        Assert.Equal(["/packs.index", pack, pack, missing], server.Asked);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task An_http_source_reads_loose_objects_from_a_server_without_packs()
    {
        byte[] bytes = Shrinks(500, 7);
        string cooked = Cooked([1], ("a.json", bytes));
        string published = Temp();
        ContentPublish.Copy(cooked, published);
        using var server = new FolderServer(published, ranges: true);

        Assert.Equal(bytes, await new HttpSource(server.Address).Read(Convert.ToHexStringLower(SHA256.HashData(bytes)), CancellationToken.None));
    }

    /// <summary>
    /// Not every server says it has no index with a 404: one that hides what it lacks answers 403, and one that shows
    /// a page for every unknown address answers 200 with that page. Loose objects are read from both.
    /// </summary>
    [Theory]
    [InlineData(403, "")]
    [InlineData(200, "<!doctype html><title>Not here</title>")]
    [Trait("Speed", "Slow")]
    public async Task An_http_source_reads_loose_objects_from_a_server_that_answers_a_missing_index_another_way(int status, string page)
    {
        byte[] bytes = Shrinks(500, 7);
        string cooked = Cooked([1], ("a.json", bytes));
        string published = Temp();
        ContentPublish.Copy(cooked, published);
        using var server = new FolderServer(published, ranges: true) { Missing = (status, page) };

        Assert.Equal(bytes, await new HttpSource(server.Address).Read(Convert.ToHexStringLower(SHA256.HashData(bytes)), CancellationToken.None));
    }

    [Fact]
    public void An_index_whose_counts_its_bytes_cant_hold_is_refused()
    {
        var index = new PackIndex(["a.pack"], new Dictionary<string, PackedObject> { [new string('a', 64)] = new(0, 0, 4, 4) });
        byte[] bytes = index.Serialize();

        // The object count follows the magic, the version, the pack count and the pack's name with its length byte.
        byte[] manyObjects = [.. bytes];
        BitConverter.TryWriteBytes(manyObjects.AsSpan(4 + 4 + 4 + 1 + "a.pack".Length), int.MaxValue);
        byte[] manyPacks = [.. bytes];
        BitConverter.TryWriteBytes(manyPacks.AsSpan(4 + 4), int.MaxValue);

        foreach (byte[] damaged in new[] { manyObjects, manyPacks })
        {
            var problem = Assert.Throws<ContentException>(() => PackIndex.Parse(damaged, "packs.index"));
            Assert.Contains("packs.index isn't a pack index this version of Super reads. Publish the game again.", problem.Message);
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task An_http_source_says_when_a_server_doesnt_answer_ranges()
    {
        byte[] bytes = Shrinks(5_000, 7);
        string cooked = Cooked([1], ("a.json", bytes));
        string published = Temp();
        ContentPublish.Copy(cooked, published, new PublishOptions { PackSize = PublishOptions.DefaultPackSize });
        using var server = new FolderServer(published, ranges: false);
        string pack = Assert.Single(PacksIn(published)).Name;

        var problem = await Assert.ThrowsAsync<HttpRequestException>(
            async () => await new HttpSource(server.Address).Read(Convert.ToHexStringLower(SHA256.HashData(bytes)), CancellationToken.None));

        Assert.Equal(
            $"{server.Address}packs/{pack} answered the whole file rather than the part asked for. Packed content needs a server that answers Range requests.",
            problem.Message);
    }
}
