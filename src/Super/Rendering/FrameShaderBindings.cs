using Rendition;

namespace Super;

/// <summary>Reuses the texture table for a view's frame inputs and uploads changed rows of writable textures.</summary>
internal sealed class FrameShaderBindings(RendererAssets assets)
{
    private readonly TextureHandle?[] _shaderTextures = new TextureHandle?[FrameShaderInputs.MaxTextures];
    private readonly WritableSlot[] _writable = new WritableSlot[FrameShaderInputs.MaxTextures];

    public FrameShaderInputs Resolve(ViewShaderInputs inputs, UploadedItems items, Content content)
    {
        var textures = inputs.Textures;
        for (int slot = 0; slot < textures.Length; slot++)
        {
            var input = textures[slot];
            ref var writable = ref _writable[slot];
            if (writable.Source is not null && writable.Source != input.Writable)
            {
                assets.DestroyTexture(writable.Handle);
                writable = default;
            }

            _shaderTextures[slot] = input.Writable is { } texture
                ? Prepare(texture, ref writable)
                : items.TextureFor(input.Texture, content);
        }

        return new FrameShaderInputs(inputs.Values, _shaderTextures);
    }

    private TextureHandle Prepare(ShaderFrameTexture texture, ref WritableSlot slot)
    {
        if (slot.Source is null)
        {
            var data = new TextureData { Width = texture.Width, Height = texture.Height, Kind = texture.Kind, Mips = [texture.Pixels] };
            slot = new WritableSlot(texture, assets.CreateTexture(data, TextureEdges.Clamp), texture.Version);
        }
        else if (slot.Version != texture.Version)
        {
            var (firstRow, rows, bytes) = texture.ChangesSince(slot.Version);
            assets.WriteTextureRows(slot.Handle, firstRow, rows, bytes.Span);
            slot = slot with { Version = texture.Version };
        }

        return slot.Handle;
    }

    private readonly record struct WritableSlot(ShaderFrameTexture? Source, TextureHandle Handle, long Version);
}
