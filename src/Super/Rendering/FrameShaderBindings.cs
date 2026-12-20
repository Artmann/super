using Rendition;

namespace Super;

/// <summary>Reuses the texture table for a view's frame inputs and uploads changed rows of writable textures.</summary>
internal sealed class FrameShaderBindings(RendererAssets assets, RendererStorageBuffers storage)
{
    private readonly TextureHandle?[] _shaderTextures = new TextureHandle?[FrameShaderInputs.MaxTextures];
    private readonly FrameComputeDispatch[] _compute = new FrameComputeDispatch[FrameComputeDispatch.MaxPerFrame];

    // Every writable texture made for the frames, each made once however it is bound. One bound by name is kept until
    // the game disposes of it; one only ever in a slot goes when no slot holds it.
    private readonly Dictionary<ShaderFrameTexture, Made> _made = [];
    private readonly List<ShaderFrameTexture> _gone = [];
    private readonly FrameShaderImage[] _images = new FrameShaderImage[FrameShaderImage.MaxPerFrame];
    private readonly FrameShaderBuffer[] _buffers = new FrameShaderBuffer[FrameShaderBuffer.MaxPerFrame];
    private readonly List<StorageBufferHandle> _readBacks = [];
    private readonly List<PlacedDraw> _placed = [];
    private readonly List<SurfaceShaderHandle> _still = [];

    public FrameShaderInputs Resolve(ViewShaderInputs inputs, UploadedItems items, Content content)
    {
        var textures = inputs.Textures;
        DropUnused(textures);
        for (int slot = 0; slot < textures.Length; slot++)
        {
            var input = textures[slot];
            _shaderTextures[slot] = input.Writable is { } texture ? Prepare(texture, kept: false) : items.TextureFor(input.Texture, content);
        }

        if (OperatingSystem.IsBrowser())
        {
            return new FrameShaderInputs(inputs.Values, _shaderTextures);
        }

        var buffers = Buffers(inputs);
        _readBacks.Clear();
        foreach (var buffer in inputs.Uses.ReadBacks)
        {
            _readBacks.Add(buffer.Prepare(storage));
        }

        return new FrameShaderInputs(inputs.Values, _shaderTextures, Dispatches(inputs), buffers,
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_readBacks), Placed(inputs, items, content), Images(inputs))
        {
            Data = inputs.Uses.Data?.Prepare(storage),
            Still = Still(inputs, items, content),
        };
    }

    // The shaders the view holds still, as the renderer numbers them: the one named through the content, and the one
    // cooked models with a shader of that name draw with. A shader that hasn't been made yet draws nothing to hold, so
    // it is left out and not waited for.
    private ReadOnlySpan<SurfaceShaderHandle> Still(ViewShaderInputs inputs, UploadedItems items, Content content)
    {
        _still.Clear();
        foreach (var named in inputs.Held.Items)
        {
            string name = ItemChecks.Require<ShaderItem>(content.Store, named.Index, 0, "ViewShaderInputs.Still", "shader").Name;
            if (items.Shaders.Named.TryGetValue(name, out var shader))
            {
                _still.Add(shader);
            }

            if (items.Shaders.OnModels.TryGetValue(name, out var onModels))
            {
                _still.Add(onModels);
            }
        }

        return System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_still);
    }

    // Each texture bound by name, made on first use, with its writes sent.
    private ReadOnlySpan<FrameShaderImage> Images(ViewShaderInputs inputs)
    {
        var bound = inputs.Named.Items;
        for (int i = 0; i < bound.Length; i++)
        {
            _images[i] = new FrameShaderImage(bound[i].Name, Prepare(bound[i].Value, kept: true));
        }

        return _images.AsSpan(0, bound.Length);
    }

    // Destroys the textures the game has disposed of, and those no name ever bound that have left the slots.
    private void DropUnused(ReadOnlySpan<(TextureRef? Texture, ShaderFrameTexture? Writable)> slots)
    {
        _gone.Clear();
        foreach (var (texture, made) in _made)
        {
            if (texture.IsDisposed || (!made.Kept && !InSlot(slots, texture)))
            {
                _gone.Add(texture);
            }
        }

        foreach (var texture in _gone)
        {
            assets.DestroyTexture(_made[texture].Handle);
            _made.Remove(texture);
        }
    }

    private static bool InSlot(ReadOnlySpan<(TextureRef? Texture, ShaderFrameTexture? Writable)> slots, ShaderFrameTexture texture)
    {
        foreach (var slot in slots)
        {
            if (slot.Writable == texture)
            {
                return true;
            }
        }

        return false;
    }

    // Each part of each placed model, with its placings' buffer made on first use and its writes sent.
    private ReadOnlySpan<PlacedDraw> Placed(ViewShaderInputs inputs, UploadedItems items, Content content)
    {
        _placed.Clear();
        foreach (var (model, placings, first, count, bounds, (color, fade)) in inputs.PlacedModels.Items)
        {
            var handle = placings.Prepare(storage);
            var tint = color ?? (model.IsBuiltIn ? DressedDraws.CubeColor : null);
            foreach (var part in items.ModelFor(model.Index, content).Parts)
            {
                if (_placed.Count == PlacedDraw.MaxPerFrame)
                {
                    throw new InvalidOperationException($"The placed models of a frame have more than {PlacedDraw.MaxPerFrame} parts between them.");
                }

                _placed.Add(new PlacedDraw(part with { Tint = tint, Fade = fade }, handle, count, bounds) { First = first });
            }
        }

        return System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_placed);
    }

    // Each bound buffer made on first use, with its writes sent.
    private ReadOnlySpan<FrameShaderBuffer> Buffers(ViewShaderInputs inputs)
    {
        var bound = inputs.Buffers.Items;
        for (int i = 0; i < bound.Length; i++)
        {
            _buffers[i] = new FrameShaderBuffer(bound[i].Name, bound[i].Value.Prepare(storage));
        }

        return _buffers.AsSpan(0, bound.Length);
    }

    private ReadOnlySpan<FrameComputeDispatch> Dispatches(ViewShaderInputs inputs)
    {
        var compute = inputs.Queued.Items;
        for (int i = 0; i < compute.Length; i++)
        {
            var command = compute[i];
            if (command.Slot < 0)
            {
                _compute[i] = new FrameComputeDispatch(command.Shader, null, command.Groups, command.Parameters);
                continue;
            }

            if (inputs.Textures[command.Slot].Writable is not { ComputeWritable: true } target)
            {
                throw new InvalidOperationException($"Compute shader {command.Shader} needs a compute-writable texture in slot {command.Slot}.");
            }

            _compute[i] = new FrameComputeDispatch(command.Shader, _made[target].Handle, command.Groups, command.Parameters);
        }

        return _compute.AsSpan(0, compute.Length);
    }

    // The texture's handle: made on first use, and sent the rows written since it was last prepared.
    private TextureHandle Prepare(ShaderFrameTexture texture, bool kept)
    {
        if (!_made.TryGetValue(texture, out var made))
        {
            // A texture the CPU never wrote keeps no pixels, so it starts from zeros made for the upload alone.
            int texel = texture.Format == TextureFormat.Rgba16f ? 8 : 4;
            byte[] pixels = texture.Pixels ?? new byte[checked(texture.Width * texture.Height * texel)];
            var data = new TextureData { Width = texture.Width, Height = texture.Height, Kind = texture.Kind, Format = texture.Format, Mips = [pixels] };
            var handle = texture.ComputeWritable && !OperatingSystem.IsBrowser()
                ? assets.CreateComputeTexture(data, texture.Edges)
                : assets.CreateTexture(data, texture.Edges);
            made = new Made(handle, texture.Version, kept);
        }
        else if (made.Version != texture.Version)
        {
            var (firstRow, rows, bytes) = texture.ChangesSince(made.Version);
            assets.WriteTextureRows(made.Handle, firstRow, rows, bytes.Span);
        }

        _made[texture] = new Made(made.Handle, texture.Version, made.Kept || kept);
        return made.Handle;
    }

    private readonly record struct Made(TextureHandle Handle, long Version, bool Kept);
}
