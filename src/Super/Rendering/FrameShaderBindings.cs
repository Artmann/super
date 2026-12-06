using Rendition;

namespace Super;

/// <summary>Reuses the texture table for a view's frame inputs and uploads changed rows of writable textures.</summary>
internal sealed class FrameShaderBindings(RendererAssets assets, RendererStorageBuffers storage)
{
    private readonly TextureHandle?[] _shaderTextures = new TextureHandle?[FrameShaderInputs.MaxTextures];
    private readonly FrameComputeDispatch[] _compute = new FrameComputeDispatch[FrameComputeDispatch.MaxPerFrame];
    private readonly WritableSlot[] _writable = new WritableSlot[FrameShaderInputs.MaxTextures];
    private readonly FrameShaderBuffer[] _buffers = new FrameShaderBuffer[FrameShaderBuffer.MaxPerFrame];
    private readonly List<StorageBufferHandle> _readBacks = [];
    private readonly List<PlacedDraw> _placed = [];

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

        if (OperatingSystem.IsBrowser())
        {
            return new FrameShaderInputs(inputs.Values, _shaderTextures);
        }

        var buffers = Buffers(inputs);
        _readBacks.Clear();
        foreach (var buffer in inputs.ReadBacks)
        {
            _readBacks.Add(buffer.Prepare(storage));
        }

        return new FrameShaderInputs(inputs.Values, _shaderTextures, Dispatches(inputs), buffers,
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_readBacks), Placed(inputs, items, content));
    }

    // Each part of each placed model, with its placings' buffer made on first use and its writes sent.
    private ReadOnlySpan<PlacedDraw> Placed(ViewShaderInputs inputs, UploadedItems items, Content content)
    {
        _placed.Clear();
        foreach (var (model, placings, first, count, bounds, color) in inputs.PlacedModels.Items)
        {
            var handle = placings.Prepare(storage);
            var tint = color ?? (model.IsBuiltIn ? DressedDraws.CubeColor : null);
            foreach (var part in items.ModelFor(model.Index, content).Parts)
            {
                if (_placed.Count == PlacedDraw.MaxPerFrame)
                {
                    throw new InvalidOperationException($"The placed models of a frame have more than {PlacedDraw.MaxPerFrame} parts between them.");
                }

                _placed.Add(new PlacedDraw(part with { Tint = tint }, handle, count, bounds) { First = first });
            }
        }

        return System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_placed);
    }

    // Each bound buffer made on first use, with its writes sent.
    private ReadOnlySpan<FrameShaderBuffer> Buffers(ViewShaderInputs inputs)
    {
        var bound = inputs.Buffers;
        for (int i = 0; i < bound.Length; i++)
        {
            _buffers[i] = new FrameShaderBuffer(bound[i].Name, bound[i].Buffer.Prepare(storage));
        }

        return _buffers.AsSpan(0, bound.Length);
    }

    private ReadOnlySpan<FrameComputeDispatch> Dispatches(ViewShaderInputs inputs)
    {
        var compute = inputs.Compute;
        for (int i = 0; i < compute.Length; i++)
        {
            var command = compute[i];
            if (command.Slot < 0)
            {
                _compute[i] = new FrameComputeDispatch(command.Shader, null, command.Groups, command.Parameters);
                continue;
            }

            var target = _writable[command.Slot];
            if (target.Source is not { ComputeWritable: true })
            {
                throw new InvalidOperationException($"Compute shader {command.Shader} needs a compute-writable texture in slot {command.Slot}.");
            }

            _compute[i] = new FrameComputeDispatch(command.Shader, target.Handle, command.Groups, command.Parameters);
        }

        return _compute.AsSpan(0, compute.Length);
    }

    private TextureHandle Prepare(ShaderFrameTexture texture, ref WritableSlot slot)
    {
        if (slot.Source is null)
        {
            var data = new TextureData { Width = texture.Width, Height = texture.Height, Kind = texture.Kind, Mips = [texture.Pixels] };
            var handle = texture.ComputeWritable && !OperatingSystem.IsBrowser()
                ? assets.CreateComputeTexture(data)
                : assets.CreateTexture(data, TextureEdges.Clamp);
            slot = new WritableSlot(texture, handle, texture.Version);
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
