using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The renderer's textures and texture arrays, and the overlay's atlas: made by handing their bytes to the next frame,
/// and let go of two frames after they're destroyed. Part of <see cref="RendererAssets"/>.
/// </summary>
internal sealed class TextureAssets(
    SceneStores stores,
    Action<Func<BakeJob, bool>> stopBakesThat,
    FinishStage finish,
    PictureCameras pictures)
{
    /// <summary>See <see cref="RendererPictures.CreatePicture"/>.</summary>
    public TextureHandle CreatePicture(int width, int height) => pictures.Create(width, height);

    /// <summary>See <see cref="RendererAssets.CreateTexture"/>.</summary>
    public TextureHandle Create(TextureData data, TextureEdges edges, bool storage = false)
    {
        // A full table destroys the texture, which drops its writes, so they never ride a frame.
        var description = GpuTexture.DescriptionOf(data, 1);
        if (storage)
        {
            description = description with { Usage = description.Usage | TextureUsage.Storage | TextureUsage.Sampled };
        }

        var texture = new GpuTexture(stores.Gpu, description) { Filter = data.Filter };
        texture.Write([data]);
        return stores.Resources.AddTexture(texture, edges);
    }

    /// <summary>See <see cref="RendererAssets.CreateTextureArray"/>.</summary>
    public TextureArrayHandle CreateArray(ReadOnlySpan<TextureData> layers)
    {
        if (layers.IsEmpty)
        {
            throw new ArgumentException("A texture array needs at least one layer.", nameof(layers));
        }

        var first = layers[0];
        for (int i = 1; i < layers.Length; i++)
        {
            var layer = layers[i];
            if (layer.Width != first.Width || layer.Height != first.Height || layer.Kind != first.Kind || layer.Format != first.Format
                || layer.Mips.Length != first.Mips.Length || layer.Filter != first.Filter)
            {
                throw new ArgumentException(
                    $"Layer {i} is {layer.Width}x{layer.Height} {layer.Kind} {layer.Format} with {layer.Mips.Length} mips and {layer.Filter} filtering, " +
                    $"but layer 0 is {first.Width}x{first.Height} {first.Kind} {first.Format} with {first.Mips.Length} mips and {first.Filter} filtering.",
                    nameof(layers));
            }
        }

        var texture = new GpuTexture(stores.Gpu, GpuTexture.DescriptionOf(first, layers.Length), new ViewDescription(Array: true)) { Filter = first.Filter };
        texture.Write(layers);
        return stores.Resources.AddTextureArray(texture);
    }

    public void WriteRows(TextureHandle texture, int firstRow, int rows, ReadOnlySpan<byte> bytes)
    {
        var textures = stores.Resources.Textures;
        if (stores.Resources.Defaults.Holds(texture) || !textures.IsLive(texture.Index))
        {
            throw new ArgumentException("The texture does not exist or belongs to the renderer.", nameof(texture));
        }

        var image = textures.TextureAt(texture.Index);
        if (image.MipCount != 1)
        {
            throw new ArgumentException("A writable texture must have one mip level.", nameof(texture));
        }

        image.WriteRows(firstRow, rows, bytes);
    }

    /// <summary>See <see cref="RendererAssets.DestroyTexture"/>.</summary>
    public void Destroy(TextureHandle texture)
    {
        if (stores.Resources.Defaults.Holds(texture) || !stores.Resources.Textures.IsLive(texture.Index))
        {
            throw new ArgumentException("The texture does not exist.", nameof(texture));
        }

        QueueDestroy(texture.Index);
    }

    /// <summary>See <see cref="RendererAssets.DestroyTextureArray"/>.</summary>
    public void DestroyArray(TextureArrayHandle array)
    {
        if (stores.Resources.Defaults.Holds(array) || !stores.Resources.TextureArrays.IsLive(array.Index))
        {
            throw new ArgumentException("The texture array does not exist.", nameof(array));
        }

        stores.Resources.TextureArrays.MarkDying(array.Index).DropWrites();
        stores.Retired.AfterLastSubmitted.FreedTextureArrays.Add(array.Index);
    }

    /// <summary>Lets go of a texture a model's material names, unless it's a default or already gone.</summary>
    public void DestroyIfLive(int slot)
    {
        var handle = new TextureHandle(slot);
        if (slot >= 0 && !stores.Resources.Defaults.Holds(handle) && stores.Resources.Textures.IsLive(handle.Index))
        {
            QueueDestroy(slot);
        }
    }

    /// <summary>See <see cref="RendererAssets.SetOverlayAtlas"/>.</summary>
    public void SetOverlayAtlas(TextureData data) => finish.SetOverlayAtlas(data, stores.Retired.AfterLastSubmitted);

    /// <summary>Marks a live texture as gone, drops any copy still waiting for it, and queues its release.</summary>
    private void QueueDestroy(int slot)
    {
        stores.ShadowWorld.Changed();
        // A background bake whose materials read it would trace a freed image.
        stopBakesThat(job => BakeReads(job, slot));
        // A picture's targets and stages go now, and the texture that shows it with the others.
        pictures.Drop(slot);

        stores.Resources.Textures.MarkDying(slot).DropWrites();
        stores.Retired.AfterLastSubmitted.FreedTextures.Add(slot);
    }

    // Whether a material of one of the job's draws names the texture in this slot.
    private bool BakeReads(BakeJob job, int slot)
    {
        foreach (ref readonly var draw in job.Area.Draws.AsSpan())
        {
            if (!stores.Resources.Materials.IsLive(draw.Material))
            {
                continue;
            }

            foreach (int texture in stores.Resources.Materials.Slots.TexturesOf(draw.Material))
            {
                if (texture == slot)
                {
                    return true;
                }
            }
        }

        return false;
    }
}

/// <summary>Updates a texture that a renderer already owns.</summary>
public static class RendererTextureWrites
{
    /// <summary>
    /// Creates an uncompressed texture which compute shaders can write: RGBA8, or RGBA16F for values past 1, such as
    /// light. <paramref name="edges"/> is what surface shaders read past its edge.
    /// </summary>
    public static TextureHandle CreateComputeTexture(this RendererAssets assets, TextureData data, TextureEdges edges = TextureEdges.Clamp)
    {
        if (data.Kind != TextureKind.Linear || data.Format is not (TextureFormat.Rgba8 or TextureFormat.Rgba16f) || data.Mips.Length != 1)
        {
            throw new ArgumentException("Compute textures use one mip of linear RGBA8 or RGBA16F pixels.", nameof(data));
        }

        return assets.Textures.Create(data, edges, storage: true);
    }

    /// <summary>Queues an update to complete rows of a single-mip texture before the next frame draws.</summary>
    public static void WriteTextureRows(this RendererAssets assets, TextureHandle texture, int firstRow, int rows, ReadOnlySpan<byte> bytes) =>
        assets.Textures.WriteRows(texture, firstRow, rows, bytes);
}

/// <summary>Makes the pictures that cameras besides the window's draw into.</summary>
public static class RendererPictures
{
    /// <summary>
    /// Makes a picture of a size in pixels and returns the texture that shows it: black until a frame gives a
    /// <see cref="PictureCamera"/> that draws into it, and after that whatever the camera last drew. Use it wherever
    /// a texture goes, such as a material's emissive texture or an overlay image. A picture keeps its size when the
    /// window changes. Making one waits for the GPU, so make it while loading. Free it with
    /// <see cref="RendererAssets.DestroyTexture"/>.
    /// </summary>
    public static TextureHandle CreatePicture(this RendererAssets assets, int width, int height) =>
        assets.Textures.CreatePicture(width, height);
}
