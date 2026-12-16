using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// The textures a list's draws and dispatches moved away from where they rest, with the state of each subresource,
/// which go back before a pass draws to them or a copy reads them, and when the play ends, so every play leaves every
/// texture where it rests. Its barriers wait to go on the list together, as one call.
/// </summary>
internal sealed unsafe class D3D12Lending
{
    private readonly List<D3D12Texture> _held = [];
    private readonly ResourceBarrier[] _barriers = new ResourceBarrier[64];
    private int _waiting;

    // Whether a texture was lent to be written since the last draw or dispatch ended.
    private bool _writing;

    /// <summary>
    /// Moves the layers of <paramref name="view"/> a draw or dispatch needs to <paramref name="needed"/>, from where its
    /// texture rests or a draw before left it: its first mip when lent to be written, as compute writes only that, and
    /// every mip it covers when lent to be sampled. A texture lent to be sampled stays so for the draws after it, which
    /// mostly sample it too, until something needs it otherwise or the play ends, so a run of draws moves it once. One
    /// lent to be written goes back when the draw or dispatch ends (<see cref="Drew"/>), since the material table may
    /// sample it at any draw, which it can't while it's written.
    /// </summary>
    public void Lend(ComPtr<ID3D12GraphicsCommandList> native, D3D12View view, D3D12Texture texture, ResourceStates needed)
    {
        var states = Hold(texture);
        // A volume's slices are one subresource.
        int layers = texture.Description.Volume ? 1 : view.Layers;
        int mips = needed == ResourceStates.UnorderedAccess ? 1 : view.Mips;
        for (int layer = view.Layer; layer < view.Layer + layers; layer++)
        {
            for (int mip = view.Mip; mip < view.Mip + mips; mip++)
            {
                uint subresource = texture.Subresource(mip, layer);
                if (states[subresource] != needed)
                {
                    Barrier(native, texture.Resource, subresource, states[subresource], needed);
                    states[subresource] = needed;
                }
            }
        }

        _writing |= needed == ResourceStates.UnorderedAccess && texture.Rest != ResourceStates.UnorderedAccess;
        Flush(native);
    }

    /// <summary>Moves what was lent to be written back to where it rests, as a draw or dispatch ends.</summary>
    public void Drew(ComPtr<ID3D12GraphicsCommandList> native)
    {
        if (_writing)
        {
            GiveBack(native, writtenOnly: true);
        }
    }

    /// <summary>Moves <paramref name="texture"/> back to where it rests if a draw lent it, before something that expects it there.</summary>
    public void GiveBack(ComPtr<ID3D12GraphicsCommandList> native, D3D12Texture texture)
    {
        if (texture.Held)
        {
            Return(native, texture, writtenOnly: false);
            _held.Remove(texture);
            Flush(native);
        }
    }

    /// <summary>Moves every lent texture back to where it rests, as a play ends.</summary>
    public void GiveBack(ComPtr<ID3D12GraphicsCommandList> native) => GiveBack(native, writtenOnly: false);

    /// <summary>Forgets every lent texture, as the list is opened again, in case a failure left some lent.</summary>
    public void Forget()
    {
        foreach (var texture in _held)
        {
            texture.Held = false;
        }

        _held.Clear();
        _waiting = 0;
        _writing = false;
    }

    private void GiveBack(ComPtr<ID3D12GraphicsCommandList> native, bool writtenOnly)
    {
        for (int i = _held.Count - 1; i >= 0; i--)
        {
            if (Return(native, _held[i], writtenOnly))
            {
                _held[i] = _held[^1];
                _held.RemoveAt(_held.Count - 1);
            }
        }

        _writing = false;
        Flush(native);
    }

    // The states of the texture's subresources, all where it rests when no draw holds it yet.
    private ResourceStates[] Hold(D3D12Texture texture)
    {
        if (!texture.Held)
        {
            texture.States ??= new ResourceStates[texture.Subresources];
            Array.Fill(texture.States, texture.Rest);
            texture.Held = true;
            _held.Add(texture);
        }

        return texture.States!;
    }

    // Moves the texture's lent subresources back, or only those lent to be written, and says whether none is left lent.
    private bool Return(ComPtr<ID3D12GraphicsCommandList> native, D3D12Texture texture, bool writtenOnly)
    {
        var states = texture.States!;
        bool rests = true;
        for (int subresource = 0; subresource < states.Length; subresource++)
        {
            var state = states[subresource];
            if (state == texture.Rest)
            {
                continue;
            }

            if (writtenOnly && state != ResourceStates.UnorderedAccess)
            {
                rests = false;
                continue;
            }

            Barrier(native, texture.Resource, (uint)subresource, state, texture.Rest);
            states[subresource] = texture.Rest;
        }

        texture.Held = !rests;
        return rests;
    }

    private void Barrier(ComPtr<ID3D12GraphicsCommandList> native, ComPtr<ID3D12Resource> resource, uint subresource,
        ResourceStates before, ResourceStates after)
    {
        if (_waiting == _barriers.Length)
        {
            Flush(native);
        }

        _barriers[_waiting] = new ResourceBarrier { Type = ResourceBarrierType.Transition };
        _barriers[_waiting].Anonymous.Transition = new ResourceTransitionBarrier(resource, subresource, before, after);
        _waiting++;
    }

    private void Flush(ComPtr<ID3D12GraphicsCommandList> native)
    {
        if (_waiting == 0)
        {
            return;
        }

        fixed (ResourceBarrier* barriers = _barriers)
        {
            native.ResourceBarrier((uint)_waiting, barriers);
        }

        _waiting = 0;
    }
}
