using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Rendition.Gpu.Web;

/// <summary>
/// The calls into <c>gpu.js</c> about the device and the canvas: what the adapter is, which view is the canvas, its size,
/// and each run of command words and the captures it copies. <see cref="WebCalls"/> holds the calls that make things.
/// </summary>
[SupportedOSPlatform("browser")]
internal static partial class WebPageCalls
{
    private const string Module = "gpu";

    [JSImport("adapterName", Module)]
    public static partial string AdapterName();

    [JSImport("maxTextureSize", Module)]
    public static partial int MaxTextureSize();

    /// <summary>Whether the page got WebGPU feature <paramref name="name"/> for the device, such as rg11b10ufloat-renderable.</summary>
    [JSImport("hasFeature", Module)]
    public static partial bool HasFeature(string name);

    [JSImport("useCanvas", Module)]
    public static partial void UseCanvas(int view);

    [JSImport("configure", Module)]
    public static partial void Configure(int width, int height);

    [JSImport("run", Module)]
    public static partial void Run([JSMarshalAs<JSType.MemoryView>] Span<int> words, bool capture);

    [JSImport("takeCapture", Module)]
    public static partial bool TakeCapture([JSMarshalAs<JSType.MemoryView>] Span<byte> pixels);

    /// <summary>The span a read-only span covers, for the calls that take a memory view, which only reads it.</summary>
    public static Span<T> Writable<T>(ReadOnlySpan<T> span) =>
        MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(span), span.Length);
}
