using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// Plays indirect draws through <c>ExecuteIndirect</c>. spirv-cross adds the first vertex and instance to the shaders'
/// indices from root constants, which a plain indirect draw doesn't set, so each draw's arguments are copied into
/// <see cref="D3D12Scratch"/> behind those constants first, and a command signature made for the pipeline's root
/// signature sets them from there. A non-indexed draw sets only the first instance, as Direct3D 12's own vertex index
/// already counts from the first vertex.
/// </summary>
internal static unsafe class D3D12Indirect
{
    // The layer's arguments: four uints for a draw, five for an indexed one, as WebGPU and Vulkan lay them out.
    private const int DrawBytes = 16;
    private const int IndexedBytes = 20;

    /// <summary>Plays a <see cref="Command.DrawIndirect"/> or <see cref="Command.DrawIndexedIndirect"/> whose words follow it.</summary>
    public static void Play(ReadOnlySpan<int> words, ComPtr<ID3D12GraphicsCommandList> native, D3D12Resources resources, D3D12ListState state,
        bool indexed)
    {
        var pipeline = state.Draw.Pipeline ?? throw new InvalidOperationException("An indirect draw came before any SetPipeline.");
        var (id, offset) = (words[1], (ulong)words[2]);
        var source = resources.Buffers.Table[id];
        state.Use(native, id, source, D3D12Draws.Read);

        // The constants first: the first vertex and instance for an indexed draw, its last two uints, and the first
        // instance for a draw, its last; then the arguments themselves. Both start 12 bytes in.
        int constants = indexed ? 8 : 4;
        var (scratch, at) = state.Scratch.Take(native);
        native.CopyBufferRegion(scratch, at, source.Resource, offset + 12, (ulong)constants);
        native.CopyBufferRegion(scratch, at + (ulong)constants, source.Resource, offset, (ulong)(indexed ? IndexedBytes : DrawBytes));
        state.Scratch.Ready(native);

        D3D12Draws.Prepare(native, resources, state, baseVertex: 0, firstInstance: 0);
        var signature = SignatureOf(resources.Device, pipeline, indexed);
        native.ExecuteIndirect(signature, 1, scratch, at, default(ComPtr<ID3D12Resource>), 0);
        D3D12Draws.Restore(native, state);
    }

    // The pipeline's command signature for indexed or plain draws, made the first time it's asked for.
    private static ComPtr<ID3D12CommandSignature> SignatureOf(ComPtr<ID3D12Device> device, D3D12Pipeline pipeline, bool indexed)
    {
        int which = indexed ? 1 : 0;
        if (pipeline.Indirect[which].Handle is not null)
        {
            return pipeline.Indirect[which];
        }

        var arguments = stackalloc IndirectArgumentDesc[2];
        arguments[0] = new IndirectArgumentDesc { Type = IndirectArgumentType.Constant };
        arguments[0].Anonymous.Constant = new IndirectArgumentDescUnionConstant
        {
            RootParameterIndex = (uint)pipeline.VertexInfoParameter,
            DestOffsetIn32BitValues = indexed ? 0u : 1u,
            Num32BitValuesToSet = indexed ? 2u : 1u,
        };
        arguments[1] = new IndirectArgumentDesc { Type = indexed ? IndirectArgumentType.DrawIndexed : IndirectArgumentType.Draw };
        var desc = new CommandSignatureDesc
        {
            ByteStride = (uint)(indexed ? 8 + IndexedBytes : 4 + DrawBytes),
            NumArgumentDescs = 2,
            PArgumentDescs = arguments,
        };
        D3D12Errors.Check(device.CreateCommandSignature(&desc, pipeline.Root, out ComPtr<ID3D12CommandSignature> made),
            $"make the indirect draws of '{pipeline.Name}'");
        pipeline.Indirect[which] = made;
        return made;
    }
}

/// <summary>
/// The buffer one command list copies each indirect draw's arguments into, behind the constants its command signature
/// sets. Each allocator has its own, since a frame slot's list may record while the last slot's frame still reads its
/// own; a buffer that ran out is kept until its allocator opens again, when the work that read it is done.
/// </summary>
internal sealed unsafe class D3D12Scratch(ComPtr<ID3D12Device> device) : IDisposable
{
    private const int Stride = 32;
    private const int FirstSize = 64 << 10;

    private sealed class Run
    {
        public ComPtr<ID3D12Resource> Buffer;
        public long Size;
        public long Used;
        public ResourceStates State = ResourceStates.Common;
        public List<ComPtr<ID3D12Resource>> Retired { get; } = [];
    }

    private readonly Dictionary<int, Run> _runs = [];
    private Run? _open;

    /// <summary>Starts again on <paramref name="allocator"/>'s buffer, whose last list is done.</summary>
    public void Open(int allocator)
    {
        if (!_runs.TryGetValue(allocator, out var run))
        {
            run = new Run();
            _runs[allocator] = run;
        }

        foreach (var retired in run.Retired)
        {
            retired.Dispose();
        }

        run.Retired.Clear();
        run.Used = 0;
        run.State = ResourceStates.Common;
        _open = run;
    }

    /// <summary>A place for one draw's constants and arguments, ready to be copied into.</summary>
    public (ComPtr<ID3D12Resource> Buffer, ulong Offset) Take(ComPtr<ID3D12GraphicsCommandList> native)
    {
        var run = _open ?? throw new InvalidOperationException("An indirect draw came before its list was opened.");
        if (run.Used + Stride > run.Size)
        {
            if (run.Buffer.Handle is not null)
            {
                Move(native, run, ResourceStates.Common);
                run.Retired.Add(run.Buffer);
            }

            run.Size = Math.Max(FirstSize, run.Size * 2);
            run.Buffer = D3D12Buffers.Make(device, HeapType.Default, run.Size, ResourceStates.Common);
            run.Used = 0;
            run.State = ResourceStates.Common;
        }

        Move(native, run, ResourceStates.CopyDest);
        long at = run.Used;
        run.Used += Stride;
        return (run.Buffer, (ulong)at);
    }

    /// <summary>Makes what was copied in readable as arguments.</summary>
    public void Ready(ComPtr<ID3D12GraphicsCommandList> native) => Move(native, _open!, ResourceStates.IndirectArgument);

    /// <summary>Moves the buffer back to common, ahead of the list closing.</summary>
    public void Settle(ComPtr<ID3D12GraphicsCommandList> native)
    {
        if (_open is { } run && run.Buffer.Handle is not null)
        {
            Move(native, run, ResourceStates.Common);
        }
    }

    public void Dispose()
    {
        foreach (var run in _runs.Values)
        {
            run.Buffer.Dispose();
            foreach (var retired in run.Retired)
            {
                retired.Dispose();
            }
        }

        _runs.Clear();
    }

    private static void Move(ComPtr<ID3D12GraphicsCommandList> native, Run run, ResourceStates state)
    {
        if (run.State != state)
        {
            D3D12ListState.Move(native, run.Buffer, uint.MaxValue, run.State, state);
            run.State = state;
        }
    }
}
