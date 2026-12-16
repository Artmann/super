using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// What a command list has set for its draws: the pipeline, the bind groups, the constants and the vertex buffers, and
/// which of them changed since the last draw. Groups and constants can be set before the pipeline, as on the other
/// backends, so they're only set on the native list at the next draw.
/// </summary>
internal sealed class D3D12DrawState
{
    public const int MaxGroups = 8;
    public const int MaxSlots = 16;

    public D3D12Pipeline? Pipeline { get; set; }

    public BindGroupId[] Bound { get; } = new BindGroupId[MaxGroups];

    /// <summary>The groups set since the last draw, a bit each.</summary>
    public int Unbound { get; set; }

    /// <summary>The constants as last set, up to the most a root signature holds.</summary>
    public int[] Constants { get; } = new int[64];

    public bool ConstantsChanged { get; set; }

    public (int Buffer, int Offset)[] Vertices { get; } = new (int, int)[MaxSlots];

    /// <summary>The vertex buffer slots set since the last draw, a bit each.</summary>
    public int VerticesChanged { get; set; }

    public void Clear()
    {
        Pipeline = null;
        Array.Clear(Bound);
        Array.Clear(Constants);
        Array.Clear(Vertices);
        Unbound = 0;
        ConstantsChanged = false;
        VerticesChanged = 0;
    }
}

/// <summary>Plays the commands that set up and make draws and dispatches.</summary>
internal static unsafe class D3D12Draws
{
    /// <summary>
    /// Every state a buffer is read in by draws, so one buffer can feed vertices, constants, storage reads and indirect
    /// draws at once, and be copied from, as indirect draws' arguments are.
    /// </summary>
    public const ResourceStates Read = ResourceStates.VertexAndConstantBuffer | ResourceStates.IndexBuffer |
        ResourceStates.NonPixelShaderResource | ResourceStates.PixelShaderResource | ResourceStates.IndirectArgument |
        ResourceStates.CopySource;

    private const ResourceStates Sampled = ResourceStates.NonPixelShaderResource | ResourceStates.PixelShaderResource;

    /// <summary>Plays the draw command at the start of <paramref name="words"/>, or returns false when it is none.</summary>
    public static bool Play(ReadOnlySpan<int> words, ComPtr<ID3D12GraphicsCommandList> native, D3D12Resources resources, D3D12ListState state)
    {
        var draw = state.Draw;
        switch ((Command)words[0])
        {
            case Command.SetPipeline:
                SetPipeline(native, draw, resources.Pipelines.Table[words[1]]);
                return true;
            case Command.SetBindGroup:
                draw.Bound[words[1]] = new BindGroupId(words[2]);
                draw.Unbound |= 1 << words[1];
                return true;
            case Command.SetConstants:
                SetConstants(words, draw);
                return true;
            case Command.SetVertexBuffer:
                draw.Vertices[words[1]] = (words[2], words[3]);
                draw.VerticesChanged |= 1 << words[1];
                state.Use(native, words[2], resources.Buffers.Table[words[2]], Read);
                return true;
            case Command.SetIndexBuffer:
                SetIndexBuffer(words, native, resources, state);
                return true;
            default:
                return Rasterize(words, native, resources, state);
        }
    }

    // Plays a viewport, scissor or draw, or returns false when the command is none of them.
    private static bool Rasterize(ReadOnlySpan<int> words, ComPtr<ID3D12GraphicsCommandList> native, D3D12Resources resources, D3D12ListState state)
    {
        switch ((Command)words[0])
        {
            case Command.SetViewport:
                var viewport = new Viewport(
                    BitConverter.Int32BitsToSingle(words[1]), BitConverter.Int32BitsToSingle(words[2]),
                    BitConverter.Int32BitsToSingle(words[3]), BitConverter.Int32BitsToSingle(words[4]), 0, 1);
                native.RSSetViewports(1, &viewport);
                return true;
            case Command.SetScissor:
                var scissor = new Silk.NET.Maths.Box2D<int>(words[1], words[2], words[1] + words[3], words[2] + words[4]);
                native.RSSetScissorRects(1, &scissor);
                return true;
            case Command.Draw:
                Prepare(native, resources, state, baseVertex: 0, firstInstance: words[4]);
                native.DrawInstanced((uint)words[1], (uint)words[2], (uint)words[3], (uint)words[4]);
                Restore(native, state);
                return true;
            case Command.DrawIndexed:
                Prepare(native, resources, state, baseVertex: words[4], firstInstance: words[5]);
                native.DrawIndexedInstanced((uint)words[1], (uint)words[2], (uint)words[3], words[4], (uint)words[5]);
                Restore(native, state);
                return true;
            case Command.DrawIndirect or Command.DrawIndexedIndirect:
                D3D12Indirect.Play(words, native, resources, state, (Command)words[0] == Command.DrawIndexedIndirect);
                return true;
            case Command.Dispatch:
                Dispatch(words, native, resources, state);
                return true;
            default:
                return false;
        }
    }

    // A dispatch, then a barrier on everything compute writes, so the next dispatch, draw or copy sees what this one
    // wrote, in order, as WebGPU promises and the Vulkan backend's barrier after each dispatch gives.
    private static void Dispatch(ReadOnlySpan<int> words, ComPtr<ID3D12GraphicsCommandList> native, D3D12Resources resources, D3D12ListState state)
    {
        Bind(native, resources, state);
        native.Dispatch((uint)words[1], (uint)words[2], (uint)words[3]);
        var barrier = new ResourceBarrier { Type = ResourceBarrierType.Uav };
        native.ResourceBarrier(1, &barrier);
        Restore(native, state);
    }

    /// <summary>Moves the storage images the last draw or dispatch moved back to where their textures rest.</summary>
    public static void Restore(ComPtr<ID3D12GraphicsCommandList> native, D3D12ListState state)
    {
        foreach (var (view, texture, moved) in state.Lent)
        {
            MoveLayers(native, view, texture, moved, back: true);
        }

        state.Lent.Clear();
    }

    // Moves the view's layers between where its texture rests and lent, the state a draw or dispatch needs it in: of its
    // first mip when lent to be written, as compute writes only that, and of every mip it covers when lent to be sampled.
    private static void MoveLayers(ComPtr<ID3D12GraphicsCommandList> native, D3D12View view, D3D12Texture texture, ResourceStates lent,
        bool back)
    {
        // A volume's slices are one subresource.
        int layers = texture.Description.Volume ? 1 : view.Layers;
        int mips = lent == ResourceStates.UnorderedAccess ? 1 : view.Mips;
        var (before, after) = back ? (lent, texture.Rest) : (texture.Rest, lent);
        for (int layer = view.Layer; layer < view.Layer + layers; layer++)
        {
            for (int mip = view.Mip; mip < view.Mip + mips; mip++)
            {
                D3D12ListState.Move(native, view.Resource, texture.Subresource(mip, layer), before, after);
            }
        }
    }

    /// <summary>Covers the whole of a target <paramref name="width"/> by <paramref name="height"/>, as a pass begins.</summary>
    public static void Cover(ComPtr<ID3D12GraphicsCommandList> native, int width, int height)
    {
        var viewport = new Viewport(0, 0, width, height, 0, 1);
        var scissor = new Silk.NET.Maths.Box2D<int>(0, 0, width, height);
        native.RSSetViewports(1, &viewport);
        native.RSSetScissorRects(1, &scissor);
    }

    private static void SetPipeline(ComPtr<ID3D12GraphicsCommandList> native, D3D12DrawState draw, D3D12Pipeline pipeline)
    {
        if (pipeline.Compute)
        {
            native.SetComputeRootSignature(pipeline.Root);
        }
        else
        {
            native.SetGraphicsRootSignature(pipeline.Root);
            native.IASetPrimitiveTopology(D3DPrimitiveTopology.D3DPrimitiveTopologyTrianglelist);
        }

        native.SetPipelineState(pipeline.State);
        draw.Pipeline = pipeline;

        // A new root signature forgets every table and constant, and the strides may differ.
        draw.Unbound = (1 << D3D12DrawState.MaxGroups) - 1;
        draw.ConstantsChanged = true;
        draw.VerticesChanged = (1 << D3D12DrawState.MaxSlots) - 1;
    }

    private static void SetConstants(ReadOnlySpan<int> words, D3D12DrawState draw)
    {
        if (draw.Pipeline is null)
        {
            throw new InvalidOperationException("SetConstants came before any SetPipeline.");
        }

        var (offset, bytes) = (words[1], words[2]);
        words.Slice(3, (bytes + 3) / 4).CopyTo(draw.Constants.AsSpan(offset / 4));
        draw.ConstantsChanged = true;
    }

    private static void SetIndexBuffer(ReadOnlySpan<int> words, ComPtr<ID3D12GraphicsCommandList> native, D3D12Resources resources,
        D3D12ListState state)
    {
        var buffer = resources.Buffers.Table[words[1]];
        state.Use(native, words[1], buffer, Read);
        var view = new IndexBufferView
        {
            BufferLocation = buffer.Resource.GetGPUVirtualAddress() + (ulong)words[2],
            SizeInBytes = (uint)(buffer.Description.Size - words[2]),
            Format = Silk.NET.DXGI.Format.FormatR32Uint,
        };
        native.IASetIndexBuffer(&view);
    }

    /// <summary>
    /// Sets on the native list what changed since the last draw: tables, constants, vertex buffers, and the first vertex
    /// and instance spirv-cross adds to the indices, since Direct3D 12's own don't count them. Buffers the groups hold
    /// move to be read, or written where the shaders write them, and storage images to be written; see <see cref="Restore"/>.
    /// </summary>
    public static void Prepare(ComPtr<ID3D12GraphicsCommandList> native, D3D12Resources resources, D3D12ListState state,
        int baseVertex, int firstInstance)
    {
        var pipeline = Bind(native, resources, state);
        SetVertexBuffers(native, resources, state.Draw, pipeline);
        if (pipeline.VertexInfoParameter >= 0)
        {
            var first = stackalloc int[] { baseVertex, firstInstance };
            native.SetGraphicsRoot32BitConstants((uint)pipeline.VertexInfoParameter, 2, first, 0);
        }
    }

    // What a draw and a dispatch both set: the groups' tables and resources, and the constants.
    private static D3D12Pipeline Bind(ComPtr<ID3D12GraphicsCommandList> native, D3D12Resources resources, D3D12ListState state)
    {
        var draw = state.Draw;
        var pipeline = draw.Pipeline ?? throw new InvalidOperationException("A draw or dispatch came before any SetPipeline.");
        SetGroups(native, resources, state, pipeline);
        if (draw.ConstantsChanged && pipeline.ConstantsParameter >= 0)
        {
            fixed (int* constants = draw.Constants)
            {
                if (pipeline.Compute)
                {
                    native.SetComputeRoot32BitConstants((uint)pipeline.ConstantsParameter, (uint)pipeline.ConstantsWords, constants, 0);
                }
                else
                {
                    native.SetGraphicsRoot32BitConstants((uint)pipeline.ConstantsParameter, (uint)pipeline.ConstantsWords, constants, 0);
                }
            }
        }

        draw.ConstantsChanged = false;
        return pipeline;
    }

    // Moves the bound groups' buffers and storage images, and sets the tables of the groups set since the last draw and
    // of the arrays without a size, which a new pipeline forgets too.
    private static void SetGroups(ComPtr<ID3D12GraphicsCommandList> native, D3D12Resources resources, D3D12ListState state,
        D3D12Pipeline pipeline)
    {
        var draw = state.Draw;
        for (int group = 0; group < pipeline.Groups.Length; group++)
        {
            if (draw.Bound[group].Value == 0)
            {
                continue;
            }

            var bound = resources.Groups[draw.Bound[group]];
            UseBuffers(native, resources, state, group, bound);
            UseImages(native, resources, state, group, bound);
            if ((draw.Unbound & (1 << group)) != 0)
            {
                var (views, samplers) = pipeline.Tables[group];
                SetTable(native, pipeline, views, bound.Tables.Resources);
                SetTable(native, pipeline, samplers, bound.Tables.Samplers);
            }
        }

        if (draw.Unbound != 0)
        {
            foreach (var (parameter, samplers, arrays) in pipeline.Unsized)
            {
                var run = arrays ? resources.Heaps.Arrays : resources.Heaps.Table;
                SetTable(native, pipeline, parameter, samplers ? run.Samplers : run.Resources);
            }
        }

        draw.Unbound = 0;
    }

    // Moves each buffer the group holds to be read, or written where the pipeline's shaders write it.
    private static void UseBuffers(ComPtr<ID3D12GraphicsCommandList> native, D3D12Resources resources, D3D12ListState state, int group,
        D3D12BindGroup bound)
    {
        foreach (var (binding, buffer) in bound.Buffers)
        {
            var needed = state.Draw.Pipeline!.Writes(group, binding) ? ResourceStates.UnorderedAccess : Read;
            state.Use(native, buffer, resources.Buffers.Table[buffer], needed);
        }
    }

    // Moves each image the group lends from where its texture rests to be written, or read where the shaders only read
    // it, noting it to move back once the draw or dispatch is made. A view held twice moves once.
    private static void UseImages(ComPtr<ID3D12GraphicsCommandList> native, D3D12Resources resources, D3D12ListState state, int group,
        D3D12BindGroup bound)
    {
        foreach (var (binding, id) in bound.Images)
        {
            var view = resources.ViewTable[id];
            var texture = resources.Textures.Table[view.Texture];
            var needed = state.Draw.Pipeline!.Writes(group, binding) ? ResourceStates.UnorderedAccess : Sampled;
            if (texture.Rest == needed || state.Lent.Exists(lent => lent.View == view))
            {
                continue;
            }

            MoveLayers(native, view, texture, needed, back: false);
            state.Lent.Add((view, texture, needed));
        }
    }

    private static void SetTable(ComPtr<ID3D12GraphicsCommandList> native, D3D12Pipeline pipeline, int parameter, GpuDescriptorHandle table)
    {
        if (parameter < 0 || table.Ptr == 0)
        {
            return;
        }

        if (pipeline.Compute)
        {
            native.SetComputeRootDescriptorTable((uint)parameter, table);
        }
        else
        {
            native.SetGraphicsRootDescriptorTable((uint)parameter, table);
        }
    }

    private static void SetVertexBuffers(ComPtr<ID3D12GraphicsCommandList> native, D3D12Resources resources, D3D12DrawState draw,
        D3D12Pipeline pipeline)
    {
        for (int slot = 0; slot < pipeline.Strides.Length; slot++)
        {
            var (id, offset) = draw.Vertices[slot];
            if ((draw.VerticesChanged & (1 << slot)) == 0 || id == 0)
            {
                continue;
            }

            var buffer = resources.Buffers.Table[id];
            var view = new VertexBufferView
            {
                BufferLocation = buffer.Resource.GetGPUVirtualAddress() + (ulong)offset,
                SizeInBytes = (uint)(buffer.Description.Size - offset),
                StrideInBytes = (uint)pipeline.Strides[slot],
            };
            native.IASetVertexBuffers((uint)slot, 1, &view);
        }

        draw.VerticesChanged = 0;
    }
}
