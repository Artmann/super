using System.Net;
using System.Net.Http.Headers;
using System.Runtime.Versioning;

namespace Super;

/// <summary>
/// Somewhere cooked objects come from, by their hash, such as a folder, a web server or a cache. A game's content
/// tries its sources in order, and the first one that has an object gives it. Every object is checked against its hash
/// before anything reads it, so a source can't hand over the wrong bytes. Add one with
/// <see cref="ContentServices.AddContentSource"/>.
/// </summary>
public interface IContentSource
{
    /// <summary>
    /// The object's bytes, or null when this source doesn't have it. Throw when the source can't say, such as when the
    /// network is down, and the next source is tried.
    /// </summary>
    ValueTask<byte[]?> Read(string hash, CancellationToken cancellation);

    /// <summary>
    /// Hands over an object another source gave, once it matched its hash, so a cache can keep it. Most sources keep
    /// nothing. A failure here is only reported; the object has arrived.
    /// </summary>
    ValueTask Arrived(string hash, byte[] bytes, CancellationToken cancellation) => default;

    /// <summary>
    /// The bytes of the source's own <c>content.manifest</c>, or null when it has none, as a cache doesn't. A game reads
    /// it when it mounts the source, with <c>content.Mount(...)</c>.
    /// </summary>
    ValueTask<byte[]?> Manifest(CancellationToken cancellation) => ValueTask.FromResult<byte[]?>(null);
}

/// <summary>
/// A folder laid out as cooked content is, with each object at <c>objects/ab/abcd…</c> or in the pack files a publish
/// writes, such as a published game's <c>content</c> folder on a drive the game can read. With <c>keeps</c>, it also
/// keeps every object that arrives from another source, as a cache on disk.
/// </summary>
public sealed class FolderSource(string folder, bool keeps = false) : IContentSource
{
    private readonly Lazy<FolderPacks?> _packs = new(() => FolderPacks.In(Path.GetFullPath(folder)));

    /// <summary>The folder's full path.</summary>
    public string Folder { get; } = Path.GetFullPath(folder);

    public ValueTask<byte[]?> Read(string hash, CancellationToken cancellation)
    {
        if (_packs.Value is { } packs && packs.Holds(hash))
        {
            return ValueTask.FromResult<byte[]?>(packs.Read(hash, $"The object {hash}"));
        }

        return ReadFile(PathOf(hash), cancellation);
    }

    public ValueTask<byte[]?> Manifest(CancellationToken cancellation) =>
        ReadFile(Path.Combine(Folder, ContentManifest.FileName), cancellation);

    public async ValueTask Arrived(string hash, byte[] bytes, CancellationToken cancellation)
    {
        string path = PathOf(hash);
        if (!keeps || File.Exists(path))
        {
            return;
        }

        // Written beside it and moved in, so a game stopped halfway leaves no half object under the hash.
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = $"{path}.{Guid.NewGuid():N}.part";
        await File.WriteAllBytesAsync(temporary, bytes, cancellation).ConfigureAwait(false);
        try
        {
            File.Move(temporary, path, overwrite: false);
        }
        catch (IOException) when (File.Exists(path))
        {
            File.Delete(temporary);
        }
    }

    private string PathOf(string hash) => Path.Combine(Folder, ContentManifest.ObjectPath(hash));

    private static async ValueTask<byte[]?> ReadFile(string path, CancellationToken cancellation)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        return await File.ReadAllBytesAsync(path, cancellation).ConfigureAwait(false);
    }
}

/// <summary>
/// A web server that serves published content under an address, such as the folder of cooked content beside a page, a
/// CDN or a game's own server: each object at <c>objects/ab/abcd…</c>, or in the pack files a publish writes, which
/// <c>packs.index</c> under the address lists. An object in a pack is fetched alone, with a <c>Range</c> request for its
/// part of the pack. In a browser it fetches with the page's <c>fetch</c>, so the address may be relative to the page,
/// as <c>content/</c> is. Elsewhere it uses <see cref="HttpClient"/>, and the address must be absolute. A 404 means the
/// server doesn't have the object; any other failure is an error.
/// </summary>
public sealed class HttpSource : IContentSource
{
    private static readonly Lazy<HttpClient> Client = new(() => new HttpClient());

    private readonly Lock _asking = new();
    private Task<PackIndex?>? _packs;

    /// <summary>Fetches objects from under <paramref name="address"/>.</summary>
    public HttpSource(string address)
    {
        Address = address.EndsWith('/') ? address : address + "/";
        if (!OperatingSystem.IsBrowser() && !Uri.TryCreate(Address, UriKind.Absolute, out _))
        {
            throw new ArgumentException($"{address} isn't an absolute address. Only a page in a browser can fetch from an address relative to itself.", nameof(address));
        }
    }

    /// <summary>The address objects are under, ending with a slash.</summary>
    public string Address { get; }

    /// <summary>
    /// Fetches from under <paramref name="address"/> what <paramref name="packs"/> says is packed there, and any other
    /// object as a file of its own, without asking the server for its index. A page has the index of its server's packs.
    /// </summary>
    internal HttpSource(string address, PackIndex? packs)
        : this(address)
    {
        _packs = Task.FromResult(packs);
    }

    /// <summary>Where the object with this hash is fetched from when it's a file of its own.</summary>
    public string AddressOf(string hash) => Address + ContentManifest.ObjectPath(hash);

    public async ValueTask<byte[]?> Read(string hash, CancellationToken cancellation)
    {
        var packs = await Packs(cancellation).ConfigureAwait(false);
        if (packs is null || !packs.Objects.TryGetValue(hash, out var packed))
        {
            return await Get(AddressOf(hash), cancellation).ConfigureAwait(false);
        }

        string address = Address + PackIndex.PackPath(packs.Packs[packed.Pack]);
        if (OperatingSystem.IsBrowser())
        {
            return await PageFetch.Packed(address, packed, cancellation).ConfigureAwait(false);
        }

        byte[]? stored = await GetRange(address, packed.Offset, packed.Stored, cancellation).ConfigureAwait(false);
        return stored is null ? null : PackIndex.Unpack(stored, packed, $"The object {hash}");
    }

    /// <summary>
    /// The index of the packs under the address, or null when the server has none. It's asked for once; a failed ask is
    /// made again by the next read.
    /// </summary>
    private async ValueTask<PackIndex?> Packs(CancellationToken cancellation)
    {
        Task<PackIndex?> asked;
        lock (_asking)
        {
            if (_packs is null || _packs.IsFaulted || _packs.IsCanceled)
            {
                _packs = FetchPacks();
            }

            asked = _packs;
        }

        return await asked.WaitAsync(cancellation).ConfigureAwait(false);
    }

    // A server that keeps its objects as files has no index, and not every one says so with a 404: one that hides what
    // it lacks answers 403, and one that shows a page for every unknown address answers with that page.
    private async Task<PackIndex?> FetchPacks()
    {
        string address = Address + PackIndex.FileName;
        byte[]? bytes = await Get(address, CancellationToken.None, forbiddenIsMissing: true).ConfigureAwait(false);
        return bytes is null || !PackIndex.Starts(bytes) ? null : PackIndex.Parse(bytes, address);
    }

    /// <summary>Fetches <c>content.manifest</c> from the address.</summary>
    public ValueTask<byte[]?> Manifest(CancellationToken cancellation) => Get(Address + ContentManifest.FileName, cancellation);

    private static async ValueTask<byte[]?> Get(string address, CancellationToken cancellation, bool forbiddenIsMissing = false)
    {
        if (OperatingSystem.IsBrowser())
        {
            return await PageFetch.Bytes(address, forbiddenIsMissing, cancellation).ConfigureAwait(false);
        }

        using var response = await Client.Value.GetAsync(address, cancellation).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound || (forbiddenIsMissing && response.StatusCode == HttpStatusCode.Forbidden))
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"{address} answered {(int)response.StatusCode} {response.ReasonPhrase}.");
        }

        return await response.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false);
    }

    /// <summary>A part of what's at an address, or null when the server has nothing there.</summary>
    private static async ValueTask<byte[]?> GetRange(string address, long offset, int count, CancellationToken cancellation)
    {
        if (count == 0)
        {
            return [];
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.Range = new RangeHeaderValue(offset, offset + count - 1);
        using var response = await Client.Value.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        if (response.StatusCode != HttpStatusCode.PartialContent)
        {
            string answer = response.IsSuccessStatusCode
                ? "the whole file rather than the part asked for. Packed content needs a server that answers Range requests"
                : $"{(int)response.StatusCode} {response.ReasonPhrase}";
            throw new HttpRequestException($"{address} answered {answer}.");
        }

        return await response.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false);
    }
}

/// <summary>
/// The browser's Cache Storage, which keeps objects across visits and reloads, so a page that has fetched an object
/// once reads it from the disk after that. It keeps every object that arrives. Outside a secure page, such as one
/// served over plain HTTP from another machine, the browser has no Cache Storage and this source has nothing.
/// </summary>
[SupportedOSPlatform("browser")]
public sealed class BrowserCacheSource(string cache = BrowserCacheSource.DefaultCache) : IContentSource
{
    /// <summary>The cache the page keeps objects in unless told otherwise.</summary>
    public const string DefaultCache = "super-content";

    public async ValueTask<byte[]?> Read(string hash, CancellationToken cancellation) =>
        await PageFetch.Cached(cache, Key(hash), cancellation).ConfigureAwait(false);

    public ValueTask Arrived(string hash, byte[] bytes, CancellationToken cancellation)
    {
        PageFetch.Keep(cache, Key(hash), bytes);
        return default;
    }

    /// <summary>Objects are kept by their path, which their hash makes unique however many games the site serves.</summary>
    private static string Key(string hash) => "super-content/" + ContentManifest.ObjectPath(hash);
}
