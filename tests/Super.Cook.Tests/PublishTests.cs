using System.Security.Cryptography;
using System.Text;

namespace Super.Cook.Tests;

/// <summary>A published content folder holds the manifest and the objects it names, and nothing else.</summary>
public sealed class PublishTests : TempFolders
{
    private static string Put(FolderStore store, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        store.Put(hash, bytes);
        return hash;
    }

    private static HashSet<string> ObjectsIn(string folder)
    {
        string objects = Path.Combine(folder, "objects");
        return Directory.Exists(objects)
            ? Directory.EnumerateFiles(objects, "*", SearchOption.AllDirectories).Select(file => Path.GetFileName(file)).ToHashSet(StringComparer.Ordinal)
            : [];
    }

    private static Dictionary<string, ManifestEntry> Assets(params (string Name, string Hash)[] assets)
    {
        return assets.ToDictionary(asset => asset.Name, asset => new ManifestEntry(ContentKind.Data, asset.Hash, 1), StringComparer.Ordinal);
    }

    [Fact]
    public void Leaves_out_the_objects_a_cook_kept_from_the_manifest_before()
    {
        string cooked = Temp();
        string published = Path.Combine(Temp(), "content");
        var store = new FolderStore(cooked);
        string old = Put(store, "old");
        store.Commit(new ContentManifest("desktop", Assets(("a.json", old))));
        string now = Put(store, "now");
        string shared = Put(store, "shared");
        store.Commit(new ContentManifest("desktop", Assets(("a.json", now)), [shared]));

        var result = ContentPublish.Copy(cooked, published);

        Assert.Contains(old, ObjectsIn(cooked));
        Assert.Equal(new[] { now, shared }.Order(StringComparer.Ordinal), ObjectsIn(published).Order(StringComparer.Ordinal));
        Assert.Equal(File.ReadAllBytes(Path.Combine(cooked, ContentManifest.FileName)), File.ReadAllBytes(Path.Combine(published, ContentManifest.FileName)));
        Assert.Equal(new PublishResult(2, 9, 1, 3), result);
    }

    [Fact]
    public void Deletes_what_an_earlier_publish_left_that_the_manifest_no_longer_names()
    {
        string cooked = Temp();
        string published = Temp();
        var store = new FolderStore(cooked);
        string old = Put(store, "old");
        store.Commit(new ContentManifest("desktop", Assets(("a.json", old))));
        ContentPublish.Copy(cooked, published);
        File.WriteAllText(Path.Combine(published, "stray.txt"), "left by hand");
        string now = Put(store, "now");
        store.Commit(new ContentManifest("desktop", Assets(("a.json", now))));

        ContentPublish.Copy(cooked, published);

        Assert.Equal([now], ObjectsIn(published));
        Assert.False(File.Exists(Path.Combine(published, "stray.txt")));
        Assert.All(Directory.EnumerateDirectories(Path.Combine(published, "objects")), sub => Assert.NotEmpty(Directory.EnumerateFileSystemEntries(sub)));
    }

    [Fact]
    public void Refuses_a_folder_missing_an_object_its_manifest_names()
    {
        string cooked = Temp();
        var store = new FolderStore(cooked);
        string hash = Put(store, "here");
        store.Commit(new ContentManifest("desktop", Assets(("a.json", hash))));
        File.Delete(Path.Combine(cooked, "objects", hash[..2], hash));

        var exception = Assert.Throws<ContentException>(() => ContentPublish.Copy(cooked, Temp()));

        Assert.Contains($"names the object {hash} but doesn't hold it", exception.Message);
    }

    [Fact]
    public void Refuses_a_folder_with_no_manifest()
    {
        string cooked = Temp();

        var exception = Assert.Throws<ContentException>(() => ContentPublish.Copy(cooked, Temp()));

        Assert.Contains("has no content.manifest", exception.Message);
    }
}
