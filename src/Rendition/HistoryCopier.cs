using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>Keeps a copy of an image the frame drew, for the next frame to read.</summary>
internal static class HistoryCopier
{
    /// <summary>
    /// Copies the first <paramref name="extent"/> of <paramref name="frame"/> into <paramref name="history"/>, a target of
    /// the same format that is only ever sampled. The layer leaves both ready to sample.
    /// </summary>
    public static void Record(CommandList list, RenderTarget frame, RenderTarget history, GpuExtent extent) =>
        list.Copy(Whole(frame, extent), Whole(history, extent));

    /// <summary>The first <paramref name="extent"/> of <paramref name="target"/>'s first layer and mip.</summary>
    public static TextureCopy Whole(RenderTarget target, GpuExtent extent) =>
        new(target.Texture, Mip: 0, X: 0, Y: 0, Width: (int)extent.Width, Height: (int)extent.Height, FirstLayer: 0, Layers: 1);
}
