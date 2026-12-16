using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;
using Silk.NET.DXGI;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// The window, drawn through a <see cref="D3D12Swapchain"/> with an image per frame in flight. It tears when vsync is
/// off and the display allows it. Fullscreen stays the borderless window Super makes; DXGI's own exclusive mode is
/// never used.
/// </summary>
internal sealed unsafe class D3D12Surface : GpuSurface
{
    private readonly D3D12Native _native;
    private readonly D3D12Swapchain _chain;
    private readonly D3D12Captures _captures;
    private (int Width, int Height) _size;
    private bool _vsync;
    private (int Frame, ComPtr<ID3D12Resource> Image) _now;

    public D3D12Surface(D3D12Native native, ComPtr<IDXGIFactory4> factory, nint hwnd, int images, (int Width, int Height, bool Vsync) window)
    {
        _native = native;
        (_size, _vsync) = ((Math.Max(window.Width, 1), Math.Max(window.Height, 1)), window.Vsync);
        _chain = new D3D12Swapchain(native, factory, hwnd, images, _size);
        _captures = new D3D12Captures(native.Device);
    }

    public override GpuFormat Format => D3D12Formats.ToGpu(D3D12Swapchain.ViewFormat);

    public override int Width => _size.Width;

    public override int Height => _size.Height;

    /// <summary>This surface for the renderer, sized for its window. It was made with an image per frame in flight.</summary>
    public GpuSurface Take(int frames, (int Width, int Height, bool Vsync) window)
    {
        if (frames != _chain.Count)
        {
            throw new ArgumentException($"The swapchain has {_chain.Count} images, not {frames}.", nameof(frames));
        }

        Configure(window.Width, window.Height, window.Vsync, exclusive: false);
        return this;
    }

    // A window with no size, such as a minimised one, keeps the images it has until it has a size again. Vsync and
    // tearing are picked at each present, so changing them needs no new images.
    public override void Configure(int width, int height, bool vsync, bool exclusive)
    {
        _vsync = vsync;
        if (width <= 0 || height <= 0 || (width, height) == _size)
        {
            return;
        }

        _chain.Resize(width, height);
        _size = (width, height);
    }

    public override bool Acquire(int frame, out ViewId image)
    {
        var (resource, view) = _chain.Current;
        _now = (frame, resource);
        image = view;
        return true;
    }

    public override void Begin(CommandList list) =>
        Transition(_native.Queue.Played(list), ResourceStates.Present, ResourceStates.RenderTarget);

    public override void End(CommandList list)
    {
        var native = _native.Queue.Played(list);
        if (Requested is null)
        {
            Transition(native, ResourceStates.RenderTarget, ResourceStates.Present);
            return;
        }

        Transition(native, ResourceStates.RenderTarget, ResourceStates.CopySource);
        _captures.Copy(native, _now.Image, _size, TakeRequested(_now.Frame));
        Transition(native, ResourceStates.CopySource, ResourceStates.Present);
    }

    // DXGI follows the window's size itself, so a present never asks for the swapchain to be made again.
    public override bool Present()
    {
        _chain.Present(_vsync);
        return true;
    }

    public override void Collect(int frame) => _captures.Collect(frame, Format);

    public override void Dispose()
    {
        _native.Queue.WaitIdle();
        _captures.Dispose();
        _chain.Dispose();
    }

    private void Transition(ComPtr<ID3D12GraphicsCommandList> native, ResourceStates before, ResourceStates after)
    {
        var barrier = new ResourceBarrier { Type = ResourceBarrierType.Transition };
        barrier.Anonymous.Transition = new ResourceTransitionBarrier(_now.Image, uint.MaxValue, before, after);
        native.ResourceBarrier(1, &barrier);
    }
}
