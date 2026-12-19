using System.Numerics;
using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// Plays a <see cref="CommandList"/>'s words into a Direct3D 12 command list: render and compute passes, draws,
/// indirect draws, dispatches, copies, buffer clears and timestamps.
/// </summary>
internal static unsafe class D3D12Player
{
    private const int MaxTargets = 8;

    public static void Play(ReadOnlySpan<int> words, ComPtr<ID3D12GraphicsCommandList> native, D3D12Resources resources, D3D12ListState state)
    {
        for (int at = 0; at < words.Length; at += CommandListExtensions.LengthOf(words[at..]))
        {
            var command = (Command)words[at];
            var here = words[at..];
            switch (command)
            {
                case Command.BeginRenderPass:
                    BeginRenderPass(here, native, resources, state);
                    break;
                case Command.BeginComputePass:
                    // Direct3D 12 has no compute pass; dispatches go straight on the list.
                    break;
                case Command.EndPass:
                    EndPass(native, resources.Textures.Table, state.Drawn);
                    break;
                case Command.WriteTimestamp:
                    resources.Queries.Write(native, here[1], here[2]);
                    state.Stamps.Add((here[1], here[2]));
                    break;
                default:
                    if (!Copy(here, native, resources.Copies, state) && !D3D12Draws.Play(here, native, resources, state))
                    {
                        throw D3D12Errors.Unsupported($"play {command}");
                    }

                    break;
            }
        }

        // What runs after this play, the swapchain's barriers and copies and other lists, finds every texture resting.
        state.Lent.GiveBack(native);
    }

    // Plays a copy or buffer clear, or returns false when the command is neither.
    private static bool Copy(ReadOnlySpan<int> words, ComPtr<ID3D12GraphicsCommandList> native, D3D12Copies copies, D3D12ListState state)
    {
        switch ((Command)words[0])
        {
            case Command.CopyBuffer:
                copies.Buffer(native, words, state);
                return true;
            case Command.ClearBuffer:
                copies.Clear(native, words, state);
                return true;
            case Command.CopyTextureToBuffer:
                copies.ToBuffer(native, words, state);
                return true;
            case Command.CopyTextureToTexture:
                copies.Between(native, words, state);
                return true;
            default:
                return false;
        }
    }

    // A render pass is its targets bound, after clearing the ones it clears. What it doesn't clear it keeps, and a
    // target it doesn't care about keeps what it held too, which is always allowed. A texture's view moves from where
    // the texture rests to be drawn to, and back when the pass ends; a window's image the swapchain moves itself. A
    // read-only depth target stays where it rests, which depth tests can read, so shaders can sample it in the pass.
    private static void BeginRenderPass(ReadOnlySpan<int> words, ComPtr<ID3D12GraphicsCommandList> native, D3D12Resources resources,
        D3D12ListState state)
    {
        int count = words[1];
        if (count < 0 || count > MaxTargets || (count == 0 && words[2] == 0))
        {
            throw new NotSupportedException($"A render pass takes 0 to {MaxTargets} colour targets, and depth when it has none; this one has {count}.");
        }

        var depth = words.Slice(2 + count * 6, 4);
        var views = resources.ViewTable;
        var first = views[count > 0 ? words[2] : depth[0]];
        CheckLayers(words, count, first.Layers, views);

        var targets = stackalloc CpuDescriptorHandle[Math.Max(count, 1)];
        for (int i = 0; i < count; i++)
        {
            targets[i] = ColorTarget(native, resources, state, words.Slice(2 + i * 6, 6));
        }

        CpuDescriptorHandle depthTarget = default;
        if (depth[0] != 0)
        {
            depthTarget = DepthTarget(native, resources, state, depth);
        }

        native.OMSetRenderTargets((uint)count, count > 0 ? targets : null, false, depth[0] != 0 ? &depthTarget : null);
        D3D12Draws.Cover(native, first.Width, first.Height);
    }

    // A colour target moved to be drawn to, and cleared when its pass clears it: view, load and four clear floats.
    private static CpuDescriptorHandle ColorTarget(ComPtr<ID3D12GraphicsCommandList> native, D3D12Resources resources, D3D12ListState state,
        ReadOnlySpan<int> color)
    {
        var view = resources.ViewTable[color[0]];
        if (view.Texture != 0)
        {
            Draw(native, resources.Textures.Table, state, view, ResourceStates.RenderTarget);
        }

        if ((LoadOp)color[1] == LoadOp.Clear)
        {
            var clear = new Vector4(
                BitConverter.Int32BitsToSingle(color[2]), BitConverter.Int32BitsToSingle(color[3]),
                BitConverter.Int32BitsToSingle(color[4]), BitConverter.Int32BitsToSingle(color[5]));
            native.ClearRenderTargetView(view.Target, (float*)&clear, 0, (Silk.NET.Maths.Box2D<int>*)null);
        }

        return view.Target;
    }

    private static CpuDescriptorHandle DepthTarget(ComPtr<ID3D12GraphicsCommandList> native, D3D12Resources resources, D3D12ListState state,
        ReadOnlySpan<int> depth)
    {
        var view = resources.ViewTable[depth[0]];
        var load = (LoadOp)depth[1];
        if (depth[3] != 0)
        {
            if (load != LoadOp.Load)
            {
                throw new InvalidOperationException("A read-only depth target can't be cleared or thrown away, since nothing is written to it; load it.");
            }

            return view.ReadOnlyTarget;
        }

        Draw(native, resources.Textures.Table, state, view, ResourceStates.DepthWrite);
        if (load == LoadOp.Clear)
        {
            native.ClearDepthStencilView(view.Target, ClearFlags.Depth, BitConverter.Int32BitsToSingle(depth[2]), 0, 0,
                (Silk.NET.Maths.Box2D<int>*)null);
        }

        return view.Target;
    }

    // Every target of a pass covers as many layers, and more than one takes multiview, which this backend doesn't have.
    private static void CheckLayers(ReadOnlySpan<int> words, int count, int layers, IdTable<D3D12View> views)
    {
        for (int i = 0; i <= count; i++)
        {
            int view = i < count ? words[2 + i * 6] : words[2 + count * 6];
            if (view != 0 && views[view].Layers != layers)
            {
                throw new InvalidOperationException(
                    $"View {view} covers {views[view].Layers} layers and the pass's first target {layers}; every target of a pass covers as many.");
            }
        }

        if (layers > 1)
        {
            throw new NotSupportedException(
                $"The pass's targets cover {layers} layers, which takes multiview to draw at once, and this device has none; draw a layer a pass.");
        }
    }

    // Moves the view's layers from where its texture rests to state, after taking it back from the draws before that
    // sampled it, and notes it to move back when the pass ends.
    private static void Draw(ComPtr<ID3D12GraphicsCommandList> native, IdTable<D3D12Texture> textures, D3D12ListState list,
        D3D12View view, ResourceStates state)
    {
        var texture = textures[view.Texture];
        list.Lent.GiveBack(native, texture);
        for (int layer = view.Layer; layer < view.Layer + view.Layers; layer++)
        {
            D3D12ListState.Move(native, view.Resource, texture.Subresource(view.Mip, layer), texture.Rest, state);
        }

        list.Drawn.Add((view, state));
    }

    private static void EndPass(ComPtr<ID3D12GraphicsCommandList> native, IdTable<D3D12Texture> textures,
        List<(D3D12View View, ResourceStates State)> drawn)
    {
        foreach (var (view, state) in drawn)
        {
            var texture = textures[view.Texture];
            for (int layer = view.Layer; layer < view.Layer + view.Layers; layer++)
            {
                D3D12ListState.Move(native, view.Resource, texture.Subresource(view.Mip, layer), state, texture.Rest);
            }
        }

        drawn.Clear();
    }
}
