namespace Rendition.Gpu.Web;

/// <summary>The GPU layer's formats, usages and view kinds in WebGPU's words.</summary>
internal static class WebFormats
{
    private static readonly Dictionary<GpuFormat, string> Formats = new()
    {
        [GpuFormat.R8Unorm] = "r8unorm",
        [GpuFormat.R32Float] = "r32float",
        [GpuFormat.Rg16Float] = "rg16float",
        [GpuFormat.Rgba8Unorm] = "rgba8unorm",
        [GpuFormat.Rgba8UnormSrgb] = "rgba8unorm-srgb",
        [GpuFormat.Bgra8UnormSrgb] = "bgra8unorm-srgb",
        [GpuFormat.Bgra8Unorm] = "bgra8unorm",
        [GpuFormat.Rg11b10Ufloat] = "rg11b10ufloat",
        [GpuFormat.Rgba16Float] = "rgba16float",
        [GpuFormat.Rgba32Float] = "rgba32float",
        [GpuFormat.Depth32Float] = "depth32float",
        [GpuFormat.Bc4RUnorm] = "bc4-r-unorm",
        [GpuFormat.Bc5RgUnorm] = "bc5-rg-unorm",
        [GpuFormat.Bc6hRgbUfloat] = "bc6h-rgb-ufloat",
        [GpuFormat.Bc7RgbaUnorm] = "bc7-rgba-unorm",
        [GpuFormat.Bc7RgbaUnormSrgb] = "bc7-rgba-unorm-srgb",
    };

    public static string Name(GpuFormat format) =>
        Formats.TryGetValue(format, out var name) ? name : throw new ArgumentException($"WebGPU has no format for {format}.", nameof(format));

    // WebGPU's GPUTextureUsage bits.
    public static int Usage(TextureUsage usage) =>
        (usage.HasFlag(TextureUsage.CopySource) ? 0x01 : 0) |
        (usage.HasFlag(TextureUsage.CopyDestination) ? 0x02 : 0) |
        (usage.HasFlag(TextureUsage.Sampled) ? 0x04 : 0) |
        (usage.HasFlag(TextureUsage.Storage) ? 0x08 : 0) |
        (usage.HasFlag(TextureUsage.RenderTarget) ? 0x10 : 0);

    // WebGPU's GPUBufferUsage bits. A buffer the CPU writes in place is written with writeBuffer, and one it reads is
    // copied out of into a buffer of the page's own that it can map.
    public static int Usage(BufferUsage usage) =>
        (usage.HasFlag(BufferUsage.CopySource) || usage.HasFlag(BufferUsage.CpuReads) ? 0x0004 : 0) |
        (usage.HasFlag(BufferUsage.CopyDestination) || usage.HasFlag(BufferUsage.CpuWrites) ? 0x0008 : 0) |
        (usage.HasFlag(BufferUsage.Index) ? 0x0010 : 0) |
        (usage.HasFlag(BufferUsage.Vertex) ? 0x0020 : 0) |
        (usage.HasFlag(BufferUsage.Uniform) ? 0x0040 : 0) |
        (usage.HasFlag(BufferUsage.Storage) ? 0x0080 : 0) |
        (usage.HasFlag(BufferUsage.Indirect) ? 0x0100 : 0);

    /// <summary>The view dimension of <paramref name="view"/>, covering <paramref name="layers"/> layers of a texture made as <paramref name="made"/>.</summary>
    public static string Dimension(in TextureDescription made, in ViewDescription view, int layers)
    {
        if (made.Volume)
        {
            return "3d";
        }

        if (view.Cube)
        {
            return layers > 6 ? "cube-array" : "cube";
        }

        return layers > 1 || view.Array ? "2d-array" : "2d";
    }

    public static string Name(VertexFormat format) => format switch
    {
        VertexFormat.Float32 => "float32",
        VertexFormat.Float32x2 => "float32x2",
        VertexFormat.Float32x3 => "float32x3",
        VertexFormat.Float32x4 => "float32x4",
        VertexFormat.Uint32 => "uint32",
        VertexFormat.Sint32x3 => "sint32x3",
        VertexFormat.Uint8x4 => "uint8x4",
        VertexFormat.Unorm8x4 => "unorm8x4",
        _ => throw new ArgumentException($"WebGPU has no vertex format for {format}.", nameof(format)),
    };

    public static string Name(CompareFunction compare) => compare switch
    {
        CompareFunction.Always => "always",
        CompareFunction.Greater => "greater",
        CompareFunction.GreaterEqual => "greater-equal",
        CompareFunction.Equal => "equal",
        _ => throw new ArgumentException($"WebGPU has no compare function for {compare}.", nameof(compare)),
    };

    public static string Name(BlendFactor factor) => factor switch
    {
        BlendFactor.Zero => "zero",
        BlendFactor.One => "one",
        BlendFactor.SrcAlpha => "src-alpha",
        BlendFactor.OneMinusSrcAlpha => "one-minus-src-alpha",
        _ => throw new ArgumentException($"WebGPU has no blend factor for {factor}.", nameof(factor)),
    };

    public static string Name(CullMode cull) => cull switch
    {
        CullMode.None => "none",
        CullMode.Back => "back",
        CullMode.Front => "front",
        _ => throw new ArgumentException($"WebGPU has no cull mode for {cull}.", nameof(cull)),
    };
}
