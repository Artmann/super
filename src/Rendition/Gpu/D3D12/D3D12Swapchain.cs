using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;
using Silk.NET.DXGI;
using DxgiFormat = Silk.NET.DXGI.Format;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// The window's flip-model swapchain and a render target view of each image. The images are BGRA UNORM, as flip model
/// allows, and the views sRGB, so the picture is the same as Vulkan's. It is made able to tear whenever the display
/// allows it, and tears only at a present that asks to.
/// </summary>
internal sealed unsafe class D3D12Swapchain : IDisposable
{
    /// <summary>The images' format; drawing goes through <see cref="ViewFormat"/>.</summary>
    public static readonly DxgiFormat ImageFormat = D3D12Formats.ToDxgi(GpuFormat.Bgra8Unorm);

    public const DxgiFormat ViewFormat = DxgiFormat.FormatB8G8R8A8UnormSrgb;

    private const uint RenderTargetOutput = 0x20; // DXGI_USAGE_RENDER_TARGET_OUTPUT
    private const uint NoAltEnter = 0x2; // DXGI_MWA_NO_ALT_ENTER
    private const uint PresentAllowTearing = 0x200; // DXGI_PRESENT_ALLOW_TEARING

    private readonly D3D12Native _native;
    private readonly ComPtr<IDXGISwapChain3> _swapchain;
    private readonly ComPtr<ID3D12DescriptorHeap> _heap;
    private readonly uint _flags;
    private readonly ViewId[] _views;
    private readonly ComPtr<ID3D12Resource>[] _images;
    private (int Width, int Height) _size;

    public D3D12Swapchain(D3D12Native native, ComPtr<IDXGIFactory4> factory, nint hwnd, int count, (int Width, int Height) size)
    {
        _native = native;
        _flags = CanTear(factory) ? (uint)SwapChainFlag.AllowTearing : 0;
        var desc = new SwapChainDesc1
        {
            Width = (uint)size.Width,
            Height = (uint)size.Height,
            Format = ImageFormat,
            SampleDesc = new SampleDesc(1, 0),
            BufferUsage = RenderTargetOutput,
            BufferCount = (uint)count,
            Scaling = Scaling.Stretch,
            SwapEffect = SwapEffect.FlipDiscard,
            AlphaMode = AlphaMode.Unspecified,
            Flags = _flags,
        };

        // IDXGIFactory4's wrapper doesn't carry the methods it inherits, so these two go through the interface itself.
        var first = default(ComPtr<IDXGISwapChain1>);
        D3D12Start.Check(factory.Handle->CreateSwapChainForHwnd((IUnknown*)native.Queue.Native.Handle, hwnd, &desc,
            (SwapChainFullscreenDesc*)null, (IDXGIOutput*)null, first.GetAddressOf()), "make the window's swapchain");
        try
        {
            D3D12Start.Check(first.QueryInterface(out _swapchain), "make the window's swapchain");
        }
        finally
        {
            first.Dispose();
        }

        // Super makes its own borderless fullscreen, so Alt+Enter mustn't switch DXGI's exclusive mode on.
        D3D12Start.Check(factory.Handle->MakeWindowAssociation(hwnd, NoAltEnter), "take over the window");

        var heap = new DescriptorHeapDesc { Type = DescriptorHeapType.Rtv, NumDescriptors = (uint)count };
        D3D12Start.Check(native.Device.CreateDescriptorHeap(&heap, out _heap), "make the swapchain's render targets");
        _views = new ViewId[count];
        _images = new ComPtr<ID3D12Resource>[count];
        _size = size;
        MakeViews();
    }

    public int Count => _views.Length;

    /// <summary>The image the next frame draws to, and the view it draws through.</summary>
    public (ComPtr<ID3D12Resource> Image, ViewId View) Current
    {
        get
        {
            uint index = _swapchain.GetCurrentBackBufferIndex();
            return (_images[index], _views[index]);
        }
    }

    /// <summary>New images of the size given, once the GPU is done with the old ones.</summary>
    public void Resize(int width, int height)
    {
        _native.Queue.WaitIdle();
        ReleaseViews();
        D3D12Errors.Check(_swapchain.ResizeBuffers(0, (uint)width, (uint)height, DxgiFormat.FormatUnknown, _flags), "resize the swapchain");
        _size = (width, height);
        MakeViews();
    }

    // A lost device throws.
    public void Present(bool vsync)
    {
        bool tear = !vsync && _flags != 0;
        D3D12Errors.Check(_swapchain.Present(vsync ? 1u : 0u, tear ? PresentAllowTearing : 0), "present");
    }

    public void Dispose()
    {
        ReleaseViews();
        _heap.Dispose();
        _swapchain.Dispose();
    }

    private static bool CanTear(ComPtr<IDXGIFactory4> factory)
    {
        if (factory.QueryInterface(out ComPtr<IDXGIFactory5> newer) < 0)
        {
            return false;
        }

        int allowed = 0;
        bool can = newer.CheckFeatureSupport(Silk.NET.DXGI.Feature.PresentAllowTearing, &allowed, sizeof(int)) >= 0 && allowed != 0;
        newer.Dispose();
        return can;
    }

    private void MakeViews()
    {
        var start = _heap.GetCPUDescriptorHandleForHeapStart();
        uint stride = _native.Device.GetDescriptorHandleIncrementSize(DescriptorHeapType.Rtv);
        var desc = new RenderTargetViewDesc { Format = ViewFormat, ViewDimension = RtvDimension.Texture2D };
        for (int i = 0; i < _views.Length; i++)
        {
            D3D12Errors.Check(_swapchain.GetBuffer((uint)i, out _images[i]), "take the swapchain's images");
            var target = new CpuDescriptorHandle(start.Ptr + (nuint)(i * stride));
            _native.Device.CreateRenderTargetView(_images[i], &desc, target);
            _views[i] = new ViewId(_native.Views.Add(new D3D12View(_images[i], target) { Width = _size.Width, Height = _size.Height }));
        }
    }

    private void ReleaseViews()
    {
        for (int i = 0; i < _views.Length; i++)
        {
            _native.Views.Remove(_views[i].Value);
            _images[i].Dispose();
            _images[i] = default;
        }
    }
}
