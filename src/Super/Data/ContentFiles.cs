using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Rendition;

namespace Super;

/// <summary>
/// Where cooked content comes from: a manifest naming each asset, and its cooked bytes. Games read the
/// cooked folder beside the program, and tests can cook in memory.
/// </summary>
public interface IContentFiles
{
    /// <summary>What a name holds, or null when the cooked content has no such name. Names are case-sensitive.</summary>
    ContentKind? KindOf(string name);

    /// <summary>
    /// The names of every data asset under a folder, in ordinal order. Null when there are none.
    /// </summary>
    IReadOnlyList<string>? List(string folder);

    /// <summary>The cooked bytes of an asset.</summary>
    byte[] Read(string name);

    /// <summary>
    /// The cooked bytes of an asset as a stream, for big assets such as models that are read piece by piece
    /// rather than held whole. The caller disposes it. It fails the way <see cref="Read"/> does.
    /// </summary>
    Stream Open(string name) => new MemoryStream(Read(name), writable: false);

    /// <summary>
    /// An object that has no name, only its hash, such as a texture models share. The caller disposes it.
    /// </summary>
    /// <exception cref="FileNotFoundException">The content doesn't keep an object with that hash.</exception>
    Stream OpenObject(string hash) =>
        throw new NotSupportedException($"{GetType().Name} can't open objects by hash, so it can't read models that share their textures.");

    /// <summary>The parts cooked from one source, such as <c>tall</c> and <c>young</c> for <c>firs.glb</c>, in ordinal order.</summary>
    IReadOnlyList<string> Parts(string name) => [];

    /// <summary>
    /// The SHA-256 of an asset's cooked bytes, as 64 lowercase hex digits. Static draws use it as the model's
    /// identity in their bake ids. It fails the way <see cref="Read"/> does.
    /// </summary>
    string HashOf(string name) => Convert.ToHexStringLower(SHA256.HashData(Read(name)));

    /// <summary>Reads the manifest again, after the content was cooked again.</summary>
    void Refresh()
    {
    }
}

public static class ContentServices
{
    /// <summary>Reads content from somewhere other than the cooked folder beside the program.</summary>
    public static IServiceCollection AddContentFiles(this IServiceCollection services, IContentFiles files) =>
        services.AddSingleton(files);

    /// <summary>
    /// Fetches the objects the cooked folder beside the program doesn't hold from <paramref name="source"/>, such as a
    /// CDN. Sources are tried in the order they're added. A game that adds any uses only its own, so a page that should
    /// still keep objects in the browser's cache adds a <see cref="BrowserCacheSource"/> first.
    /// </summary>
    public static IServiceCollection AddContentSource(this IServiceCollection services, IContentSource source) =>
        services.AddSingleton(source);
}

/// <summary>
/// A folder of cooked content: <c>content.manifest</c> and the objects it names. A game has it beside the
/// program, in <c>content</c>. Without a manifest it's empty.
/// </summary>
public sealed class CookedFolder : IContentFiles
{
    private const string FolderName = "content";

    private readonly string _folder;
    private readonly Lazy<DevSettings?> _dev;
    private byte[] _manifestHash = [];

    /// <summary>
    /// Reads the folder, and fetches the objects it doesn't hold from <paramref name="sources"/>, in order. Without
    /// sources, every object must be in the folder.
    /// </summary>
    public CookedFolder(string folder, IReadOnlyList<IContentSource>? sources = null)
    {
        _folder = Path.GetFullPath(folder);
        _dev = new Lazy<DevSettings?>(() => DevSettings.Read(Path.Combine(_folder, "..", DevSettings.FileName)));
        Objects = new FolderObjects(_folder, sources);
        Refresh();
        Version = 0;
    }

    /// <summary>
    /// The <c>content</c> folder beside the program, with the game's own sources for objects it doesn't hold. A page
    /// in a browser without sources of its own uses the browser's cache, then the <c>content</c> folder beside the
    /// page. Elsewhere a game has its content beside it, so it has no sources unless it adds them.
    /// </summary>
    public static CookedFolder BesideProgram(IReadOnlyList<IContentSource>? sources = null)
    {
        string folder = Path.Combine(AppContext.BaseDirectory, FolderName);
        if (sources is { Count: > 0 } || !OperatingSystem.IsBrowser())
        {
            return new(folder, sources);
        }

        // The page's server holds only what the page's manifest names, so it isn't asked for a mounted bundle's objects.
        // The page holds the index of the packs its server has, so the server isn't asked for it.
        var page = new HttpSource("content/", FolderPacks.In(folder)?.Index);
        var cooked = new CookedFolder(folder, [new BrowserCacheSource(), page]);
        cooked.Objects.Arrivals!.List(page, cooked.Manifests.All.AllObjects);
        return cooked;
    }

    /// <summary>The folder's objects by hash, and what the sources bring of those it doesn't hold.</summary>
    internal FolderObjects Objects { get; }

    /// <summary>The folder's own manifest and those the game mounted, which every name is looked up in.</summary>
    internal FolderManifests Manifests { get; } = new();

    /// <summary>
    /// Counts up each time <see cref="Refresh"/> finds another manifest than before. A cook that changed nothing writes
    /// the same one again.
    /// </summary>
    internal int Version { get; private set; }

    /// <summary>The folder's full path.</summary>
    internal string Folder => _folder;

    /// <summary>What the build wrote beside the folder when the game runs from source, or null for a shipped game.</summary>
    internal DevSettings? Dev => _dev.Value;

    public ContentKind? KindOf(string name) => Manifests.All.Assets.TryGetValue(name, out var entry) ? entry.Kind : null;

    public IReadOnlyList<string>? List(string folder) => ContentNames.DataUnder(Manifests.All.Assets, folder);

    public IReadOnlyList<string> Parts(string name) => ContentNames.PartsIn(Manifests.All.Assets.Keys, name);

    public byte[] Read(string name)
    {
        return Objects.Read(Entry(name).Hash, name);
    }

    /// <summary>The hash the manifest keeps for the asset, without reading the asset.</summary>
    public string HashOf(string name) => Entry(name).Hash;

    /// <summary>
    /// Reads from the object file as the caller goes, with a buffer small enough to stay off the large
    /// object heap. The file stays open to deleting and replacing, so a cook running beside the game
    /// isn't stopped by a load in progress.
    /// </summary>
    public Stream Open(string name)
    {
        return Objects.Open(Entry(name).Hash, name);
    }

    /// <summary>Opens a listed object the way <see cref="Open"/> opens an asset.</summary>
    public Stream OpenObject(string hash)
    {
        // Only a listed hash is opened, so a damaged model can't reach a file outside the folder.
        if (!ContentManifest.IsHash(hash) || !Manifests.All.Objects.Contains(hash))
        {
            throw new FileNotFoundException($"The cooked content keeps no object {hash}. Cook it again.", hash);
        }

        return Objects.Open(hash, $"The object {hash}");
    }

    /// <summary>Reads the folder's own manifest again, keeping what was mounted.</summary>
    public void Refresh()
    {
        string path = Path.Combine(_folder, ContentManifest.FileName);
        byte[]? manifest = File.Exists(path) ? File.ReadAllBytes(path) : null;
        Manifests.Read(manifest is null ? ContentManifest.Empty : ContentManifest.Parse(manifest, path));
        byte[] hash = SHA256.HashData(manifest ?? []);
        if (!hash.AsSpan().SequenceEqual(_manifestHash))
        {
            _manifestHash = hash;
            Version++;
        }
    }

    private ManifestEntry Entry(string name)
    {
        if (!Manifests.All.Assets.TryGetValue(name, out var entry))
        {
            throw new FileNotFoundException(ContentNames.Missing(this, name), name);
        }

        return entry;
    }
}

/// <summary>The checks and messages every kind of content files share.</summary>
internal static class ContentNames
{
    /// <summary>What a value of this type names when it's written as text: a model, a sound, a texture or a data file. Null for a type that names no asset.</summary>
    public static ContentKind? KindOf(Type type)
    {
        if (type == typeof(ModelRef) || type == typeof(Rig))
        {
            return ContentKind.Model;
        }

        if (type == typeof(SoundRef))
        {
            return ContentKind.Sound;
        }

        if (type == typeof(TextureRef))
        {
            return ContentKind.Texture;
        }

        return type == typeof(AmbienceRef) ? ContentKind.Data : null;
    }

    /// <summary>Stops with a <see cref="ContentException"/> unless the name holds the wanted kind.</summary>
    public static void Require(IContentFiles files, string name, ContentKind wanted)
    {
        if (Problem(files, name, wanted) is { } problem)
        {
            throw new ContentException([problem]);
        }
    }

    /// <summary>What's wrong with naming this, or null when nothing is.</summary>
    public static string? Problem(IContentFiles files, string name, ContentKind wanted)
    {
        var kind = files.KindOf(name);
        if (kind == wanted)
        {
            return null;
        }

        return kind is { } other ? $"{name} is a {KindName(other)}, not a {KindName(wanted)}." : Missing(files, name);
    }

    /// <summary>What's wrong with naming this as a model to draw, or null when nothing is. A built-in shape's name, such as <c>cube</c>, is fine.</summary>
    public static string? ModelProblem(IContentFiles files, string name)
    {
        if (ModelRef.Shape(name) is not null)
        {
            return null;
        }

        string? problem = Problem(files, name, ContentKind.Model);

        // A name with no extension was probably meant as a shape.
        return problem is null || files.KindOf(name) is not null || name.Contains('.')
            ? problem
            : $"{problem} The built-in shapes are {string.Join(", ", ModelRef.ShapeNames[..^1])} and {ModelRef.ShapeNames[^1]}.";
    }

    /// <summary>What's wrong with animating a model, which is named, or null when nothing is. It reads only the rig at the model's front.</summary>
    public static string? RigProblem(IContentFiles files, string name)
    {
        using var stream = files.Open(name);
        return ModelFile.ReadRig(stream, name).Skeleton is null ? $"{name} was cooked without a skeleton, so it has no rig to animate." : null;
    }

    public static string Missing(IContentFiles files, string name)
    {
        string message = $"{name} isn't in the cooked content. Check the name, including its case and extension.";
        int hash = name.IndexOf('#');
        if (hash < 0)
        {
            return message;
        }

        string source = name[..hash];
        var parts = files.Parts(source);
        return parts.Count == 0 ? message : $"{message} {source} has the parts: {string.Join(", ", parts)}.";
    }

    public static string KindName(ContentKind kind) => kind.ToString().ToLowerInvariant();

    public static IReadOnlyList<string> PartsIn(IEnumerable<string> names, string source)
    {
        string prefix = source + "#";
        return names
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
            .Select(name => name[prefix.Length..])
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    public static IReadOnlyList<string>? DataUnder(IReadOnlyDictionary<string, ManifestEntry> assets, string folder)
    {
        string prefix = folder + "/";
        string[] found = assets
            .Where(pair => pair.Value.Kind == ContentKind.Data && pair.Key.StartsWith(prefix, StringComparison.Ordinal))
            .Select(pair => pair.Key)
            .Order(StringComparer.Ordinal)
            .ToArray();
        return found.Length > 0 ? found : null;
    }
}
