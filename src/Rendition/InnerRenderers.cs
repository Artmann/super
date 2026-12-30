using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>How an inner renderer draws: its picture's size in pixels, and the settings a renderer starts with.</summary>
public sealed record InnerRendererOptions(int Width, int Height)
{
    /// <summary>How many texels across each of the sun's cascade maps starts. See <see cref="RendererOptions.ShadowResolution"/>.</summary>
    public int ShadowResolution { get; init; } = 2048;
}

/// <summary>
/// Makes inner renderers: a second <see cref="Renderer"/> on an outer renderer's Vulkan device, with every store, light,
/// stage and frame slot of its own, whose frames are drawn into a texture in the outer renderer's table. See "An inner
/// renderer" in docs/design/rendition.md.
/// </summary>
public static class InnerRenderers
{
    /// <summary>
    /// A second renderer on <paramref name="outer"/>'s device, which draws a scene of its own into
    /// <paramref name="picture"/>, made in the outer renderer's table as a sampled render target, black until the
    /// first frame. Draw its frames before the outer renderer's, on the same thread. A frame of another size makes the
    /// picture again at that size, under the same handle, which waits for the GPU but keeps everything else the
    /// renderer holds. Dispose it before the outer renderer, then free the picture with
    /// <see cref="RendererAssets.DestroyTexture"/>. Waits for the GPU. Needs Vulkan.
    /// </summary>
    /// <exception cref="NotSupportedException">On a backend other than Vulkan.</exception>
    public static Renderer Create(Renderer outer, InnerRendererOptions options, out TextureHandle picture)
    {
        var stores = outer.FrameParts.SceneStores;
        var vulkan = stores.Vulkan ?? throw new NotSupportedException("An inner renderer needs Vulkan.");
        var (width, height) = (options.Width, options.Height);
        CheckSize(stores, width, height);
        var output = Black(stores.Gpu, width, height);
        // A full table frees the texture and throws.
        var made = picture = stores.Resources.AddTexture(output, TextureEdges.Clamp);
        try
        {
            return new Renderer(new RendererOptions
            {
                Surface = RendererSurface.Into(TargetOf(vulkan, output), (newWidth, newHeight) =>
                {
                    CheckSize(stores, newWidth, newHeight);
                    var again = Black(stores.Gpu, newWidth, newHeight);
                    stores.Resources.Textures.Replace(made.Index, again, clampEdges: true);
                    return TargetOf(vulkan, again);
                }),
                // Its device is Vulkan's: a failure to start is an error, not a reason to try another backend.
                Backend = GpuBackend.Vulkan,
                Width = width,
                Height = height,
                ShadowResolution = options.ShadowResolution,
            });
        }
        catch
        {
            stores.Resources.Textures.MarkDying(picture.Index);
            stores.Resources.Textures.Release(picture.Index);
            throw;
        }
    }

    /// <summary>Whether the GPU <paramref name="outer"/> draws with can hold an inner renderer's picture of this size.</summary>
    public static bool Holds(Renderer outer, int width, int height) => Holds(outer.FrameParts.SceneStores, width, height);

    private static bool Holds(SceneStores stores, int width, int height) =>
        width >= 1 && height >= 1 && width <= stores.MaxImageSize && height <= stores.MaxImageSize;

    private static void CheckSize(SceneStores stores, int width, int height)
    {
        if (!Holds(stores, width, height))
        {
            int max = stores.MaxImageSize;
            throw new ArgumentException($"An inner renderer's picture is from 1x1 to {max}x{max} pixels, not {width}x{height}.");
        }
    }

    private static InnerTarget TargetOf(VulkanParts vulkan, GpuTexture output)
    {
        var bridge = vulkan.Gpu.Bridge;
        return new InnerTarget(vulkan.Context, bridge.ImageOf(output.Id), bridge.HandleOf(output.WholeView), output.Width, output.Height);
    }

    /// <summary>The texture an inner renderer draws into, filled with black, in the layout a sampled texture rests in.</summary>
    private static GpuTexture Black(GpuDevice gpu, int width, int height)
    {
        var output = new GpuTexture(gpu, new TextureDescription(
            width, height, InnerTarget.Format, TextureUsage.Sampled | TextureUsage.RenderTarget | TextureUsage.CopySource));
        var black = new byte[width * height * 4];
        for (int i = 3; i < black.Length; i += 4)
        {
            black[i] = 255;
        }

        output.WriteRows(0, height, black);
        // The inner renderer's first frame moves the texture out of the layout the write leaves it in.
        gpu.Queue.Flush();
        return output;
    }
}
