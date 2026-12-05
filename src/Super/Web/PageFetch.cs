using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Super;

/// <summary>
/// The page's <c>fetch</c> and Cache Storage, through <c>loader.js</c>, for <see cref="HttpSource"/> and
/// <see cref="BrowserCacheSource"/>. Bytes come back as a JavaScript array and are copied into .NET's memory once.
/// </summary>
[SupportedOSPlatform("browser")]
internal static partial class PageFetch
{
    /// <summary>The bytes at an address, or null when the server says it has nothing there (404).</summary>
    public static async Task<byte[]?> Bytes(string address, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        return Copied(await FetchObject(address).ConfigureAwait(false));
    }

    /// <summary>What the cache keeps under a key, or null when it keeps nothing there or the page has no caches.</summary>
    public static async Task<byte[]?> Cached(string cache, string key, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        return Copied(await CachedObject(cache, key).ConfigureAwait(false));
    }

    /// <summary>Keeps bytes in the cache. The page copies them at once and writes them in the background.</summary>
    public static void Keep(string cache, string key, byte[] bytes) => KeepObject(cache, key, bytes);

    private static byte[]? Copied(JSObject? array)
    {
        if (array is null)
        {
            return null;
        }

        using (array)
        {
            var bytes = new byte[array.GetPropertyAsInt32("length")];
            CopyObject(array, bytes);
            return bytes;
        }
    }

    [JSImport("fetchObject", "super")]
    [return: JSMarshalAs<JSType.Promise<JSType.Object>>]
    private static partial Task<JSObject?> FetchObject(string address);

    [JSImport("cachedObject", "super")]
    [return: JSMarshalAs<JSType.Promise<JSType.Object>>]
    private static partial Task<JSObject?> CachedObject(string cache, string key);

    [JSImport("keepObject", "super")]
    private static partial void KeepObject(string cache, string key, [JSMarshalAs<JSType.MemoryView>] Span<byte> bytes);

    [JSImport("copyObject", "super")]
    private static partial void CopyObject(JSObject array, [JSMarshalAs<JSType.MemoryView>] Span<byte> to);
}
