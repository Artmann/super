using System.Numerics;
using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// Plays a <see cref="CommandList"/>'s words into a Direct3D 12 command list. So far it plays render passes that clear
/// their colour targets, copies, buffer clears and timestamps; any other command throws
/// <see cref="NotSupportedException"/> naming it.
/// </summary>
internal static unsafe class D3D12Player
{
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
                case Command.EndPass:
                    MoveDrawn(native, resources.Textures.Table, state.Drawn, ResourceStates.RenderTarget, rest: true);
                    state.Drawn.Clear();
                    break;
                case Command.CopyBuffer:
                    resources.Copies.Buffer(native, here, state);
                    break;
                case Command.ClearBuffer:
                    resources.Copies.Clear(native, here, state);
                    break;
                case Command.CopyTextureToBuffer:
                    resources.Copies.ToBuffer(native, here, state);
                    break;
                case Command.CopyTextureToTexture:
                    resources.Copies.Between(native, here);
                    break;
                case Command.WriteTimestamp:
                    resources.Queries.Write(native, here[1], here[2]);
                    state.Stamps.Add((here[1], here[2]));
                    break;
                default:
                    throw D3D12Errors.Unsupported($"play {command}");
            }
        }
    }

    // A render pass is its targets bound, after clearing the ones it clears. What it doesn't clear it keeps, and a
    // target it doesn't care about keeps what it held too, which is always allowed. A texture's view moves from where
    // the texture rests to be drawn to, and back when the pass ends; a window's image the swapchain moves itself.
    private static void BeginRenderPass(ReadOnlySpan<int> words, ComPtr<ID3D12GraphicsCommandList> native, D3D12Resources resources,
        D3D12ListState state)
    {
        int count = words[1];
        if (words[2 + count * 6] != 0)
        {
            throw D3D12Errors.Unsupported("draw with depth");
        }

        var targets = stackalloc CpuDescriptorHandle[count];
        for (int i = 0; i < count; i++)
        {
            var view = resources.ViewTable[words[2 + i * 6]];
            targets[i] = view.Target;
            if (view.Texture != 0)
            {
                state.Drawn.Add(view);
            }
        }

        MoveDrawn(native, resources.Textures.Table, state.Drawn, ResourceStates.RenderTarget, rest: false);
        for (int i = 0; i < count; i++)
        {
            var color = words.Slice(2 + i * 6, 6);
            if ((LoadOp)color[1] == LoadOp.Clear)
            {
                var clear = new Vector4(
                    BitConverter.Int32BitsToSingle(color[2]), BitConverter.Int32BitsToSingle(color[3]),
                    BitConverter.Int32BitsToSingle(color[4]), BitConverter.Int32BitsToSingle(color[5]));
                native.ClearRenderTargetView(targets[i], (float*)&clear, 0, (Silk.NET.Maths.Box2D<int>*)null);
            }
        }

        native.OMSetRenderTargets((uint)count, targets, false, (CpuDescriptorHandle*)null);
    }

    // Moves the drawn views' layers between where their textures rest and state: to it, or back to rest from it.
    private static void MoveDrawn(ComPtr<ID3D12GraphicsCommandList> native, IdTable<D3D12Texture> textures, List<D3D12View> drawn,
        ResourceStates state, bool rest)
    {
        foreach (var view in drawn)
        {
            var texture = textures[view.Texture];
            var (before, after) = rest ? (state, texture.Rest) : (texture.Rest, state);
            for (int layer = view.Layer; layer < view.Layer + view.Layers; layer++)
            {
                D3D12ListState.Move(native, view.Resource, texture.Subresource(view.Mip, layer), before, after);
            }
        }
    }
}
