using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Rendition.Gpu.Web;

/// <summary>
/// The calls into <c>gpu.js</c> that make and destroy things: gpu.js, the page's side of the browser's GPU layer, holds the
/// WebGPU device and every object made on it by the id the C# side gave it. The page asks for the device before the
/// game starts, so it is there by the first call. <see cref="WebPageCalls"/> holds the calls about the canvas.
/// </summary>
[SupportedOSPlatform("browser")]
internal static partial class WebCalls
{
    private const string Module = "gpu";

    [JSImport("createTexture", Module)]
    public static partial void CreateTexture(int id, int width, int height, int depth, int mips, string format, int usage, string dimension);

    [JSImport("createView", Module)]
    public static partial void CreateView(int id, int texture, string dimension, int baseMip, int mips, int baseLayer, int layers);

    [JSImport("destroyTexture", Module)]
    public static partial void DestroyTexture(int id);

    [JSImport("writeTexture", Module)]
    public static partial void WriteTexture(
        int texture, int mip, int layer, int firstRow, int width, int rows, int bytesPerRow, [JSMarshalAs<JSType.MemoryView>] Span<byte> bytes);

    [JSImport("createBuffer", Module)]
    public static partial void CreateBuffer(int id, double size, int usage, bool read);

    [JSImport("writeBuffer", Module)]
    public static partial void WriteBuffer(int id, double offset, [JSMarshalAs<JSType.MemoryView>] Span<byte> bytes);

    [JSImport("destroyBuffer", Module)]
    public static partial void DestroyBuffer(int id);

    [JSImport("readBuffer", Module)]
    public static partial void ReadBuffer(int id);

    [JSImport("takeRead", Module)]
    public static partial bool TakeRead(int id, [JSMarshalAs<JSType.MemoryView>] Span<byte> bytes);

    [JSImport("createSampler", Module)]
    public static partial void CreateSampler(int id, bool linear, bool repeat, bool mipmapped, bool compare, int anisotropy);

    [JSImport("createShader", Module)]
    public static partial void CreateShader(int id, string name, string code);

    [JSImport("createRenderPipeline", Module)]
    public static partial void CreateRenderPipeline(int id, string description);

    [JSImport("createComputePipeline", Module)]
    public static partial void CreateComputePipeline(int id, int shader);

    [JSImport("destroyPipeline", Module)]
    public static partial void DestroyPipeline(int id);

    [JSImport("createBindGroup", Module)]
    public static partial void CreateBindGroup(int id, int pipeline, int group, [JSMarshalAs<JSType.Array<JSType.Number>>] int[] entries);

    [JSImport("destroyBindGroup", Module)]
    public static partial void DestroyBindGroup(int id);
}
