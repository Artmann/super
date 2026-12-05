using System.Net;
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
/// A folder laid out as cooked content is, with each object at <c>objects/ab/abcd…</c>, such as a published game's
/// <c>content</c> folder on a drive the game can read. With <c>keeps</c>, it also keeps every object that arrives from
/// another source, as a cache on disk.
/// </summary>
public sealed class FolderSource(string folder, bool keeps = false) : IContentSource
{
    /// <summary>The folder's full path.</summary>
    public string Folder { get; } = Path.GetFullPath(folder);

    public ValueTask<byte[]?> Read(string hash, CancellationToken cancellation) => ReadFile(PathOf(hash), cancellation);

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
/// A web server that serves each object at <c>objects/ab/abcd…</c> under an address, such as the folder of cooked
/// content beside a page, a CDN or a game's own server. In a browser it fetches with the page's <c>fetch</c>, so the
/// address may be relative to the page, as <c>content/</c> is. Elsewhere it uses <see cref="HttpClient"/>, and the
/// address must be absolute. A 404 means the server doesn't have the object; any other failure is an error.
/// </summary>
public sealed class HttpSource : IContentSource
{
    private static readonly Lazy<HttpClient> Client = new(() => new HttpClient());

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

    /// <summary>Where the object with this hash is fetched from.</summary>
    public string AddressOf(string hash) => Address + ContentManifest.ObjectPath(hash);

    public ValueTask<byte[]?> Read(string hash, CancellationToken cancellation) => Get(AddressOf(hash), cancellation);

    /// <summary>Fetches <c>content.manifest</c> from the address.</summary>
    public ValueTask<byte[]?> Manifest(CancellationToken cancellation) => Get(Address + ContentManifest.FileName, cancellation);

    private static async ValueTask<byte[]?> Get(string address, CancellationToken cancellation)
    {
        if (OperatingSystem.IsBrowser())
        {
            return await PageFetch.Bytes(address, cancellation).ConfigureAwait(false);
        }

        using var response = await Client.Value.GetAsync(address, cancellation).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"{address} answered {(int)response.StatusCode} {response.ReasonPhrase}.");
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
