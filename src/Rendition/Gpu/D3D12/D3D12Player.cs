using System.Numerics;
using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// Plays a <see cref="CommandList"/>'s words into a Direct3D 12 command list. So far it plays render passes that clear
/// their colour targets; any other command throws <see cref="NotSupportedException"/> naming it.
/// </summary>
internal static unsafe class D3D12Player
{
    public static void Play(ReadOnlySpan<int> words, ComPtr<ID3D12GraphicsCommandList> native, IdTable<D3D12View> views)
    {
        for (int at = 0; at < words.Length; at += CommandListExtensions.LengthOf(words[at..]))
        {
            var command = (Command)words[at];
            switch (command)
            {
                case Command.BeginRenderPass:
                    BeginRenderPass(words[at..], native, views);
                    break;
                case Command.EndPass:
                    break;
                default:
                    throw D3D12Errors.Unsupported($"play {command}");
            }
        }
    }

    // A render pass is its targets bound, after clearing the ones it clears. What it doesn't clear it keeps, and a
    // target it doesn't care about keeps what it held too, which is always allowed.
    private static void BeginRenderPass(ReadOnlySpan<int> words, ComPtr<ID3D12GraphicsCommandList> native, IdTable<D3D12View> views)
    {
        int count = words[1];
        if (words[2 + count * 6] != 0)
        {
            throw D3D12Errors.Unsupported("draw with depth");
        }

        var targets = stackalloc CpuDescriptorHandle[count];
        for (int i = 0; i < count; i++)
        {
            var color = words.Slice(2 + i * 6, 6);
            targets[i] = views[color[0]].Target;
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
}
