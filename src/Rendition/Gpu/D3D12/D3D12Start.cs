using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;
using D3D12Api = Silk.NET.Direct3D12.D3D12;
using Silk.NET.DXGI;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// Starts Direct3D 12: picks the GPU, checks it meets the floor (feature level 11_0, resource binding tier 2, shader
/// model 6.0, typed loads of more formats), turns the debug layer on when validation is asked for, and makes the window's swapchain, so a GPU or a
/// window Direct3D 12 can't draw to fails here and <see cref="GpuBackend.Auto"/> moves on to Vulkan.
/// </summary>
internal static unsafe class D3D12Start
{
    /// <summary>The widest texture every feature level 11_0 GPU makes.</summary>
    private const int MaxImageSize = 16384;

    private const uint FactoryDebug = 0x1; // DXGI_CREATE_FACTORY_DEBUG
    private const int NotFound = unchecked((int)0x887A0002); // DXGI_ERROR_NOT_FOUND

    /// <summary>What <see cref="TryAdapter"/> says for a software device when only hardware will do.</summary>
    private const string Skipped = "";

    /// <summary>
    /// The device and the swapchain for <paramref name="hwnd"/>, sized as <paramref name="options"/> asks. Throws
    /// <see cref="GpuStartException"/> saying why when either can't be made.
    /// </summary>
    public static GpuStart Make(RendererOptions options, nint hwnd)
    {
        CheckWindow(hwnd);
        D3D12Shaders.CheckBuilt(D3D12Shaders.GameFolder);

        // The device owns the Direct3D 12 API once it's made; until then a failure lets the API go here.
        var d3d12 = D3D12Api.GetApi();
        var dxgi = DXGI.GetApi(null);
        var factory = default(ComPtr<IDXGIFactory4>);
        D3D12Gpu? gpu = null;
        try
        {
            if (options.EnableValidation)
            {
                EnableDebugLayer(d3d12, options.CheckOnGpu);
            }

            Check(dxgi.CreateDXGIFactory2(options.EnableValidation ? FactoryDebug : 0, out factory), "make a DXGI factory");
            var (device, info) = options.UseWarp ? Warp(d3d12, factory) : Fastest(d3d12, factory);
            var made = new D3D12Gpu(d3d12, device, Abilities(info), Health(device, factory, info, options.EnableValidation));
            gpu = made;
            var surface = new D3D12Surface(made.Native, factory, hwnd, FrameRing.Count, (options.Width, options.Height, !options.DisableVsync));
            return new GpuStart(made, (frames, window) => surface.Take(frames, window), MaxImageSize)
            {
                Unclaimed = surface,
                CreateMaterialTable = () => new D3D12MaterialTable(made),
            };
        }
        catch
        {
            ((IDisposable?)gpu ?? d3d12).Dispose();
            throw;
        }
        finally
        {
            factory.Dispose();
            dxgi.Dispose();
        }
    }

    private static void CheckWindow(nint hwnd)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new GpuStartException("Direct3D 12 runs on Windows only.");
        }

        if (hwnd == 0)
        {
            throw new GpuStartException("Direct3D 12 draws into a window, and this renderer has none.");
        }
    }

    // The debug layer has to be on before the device is made. Windows has it once its Graphics Tools feature is added.
    // Checking on the GPU too finds a shader using a texture in the wrong state, which the debug layer alone can't see.
    private static void EnableDebugLayer(D3D12Api d3d12, bool checkOnGpu)
    {
        if (d3d12.GetDebugInterface(out ComPtr<ID3D12Debug> debug) < 0)
        {
            throw new GpuStartException(
                "Direct3D 12's debug layer was asked for but isn't installed. Add Graphics Tools in Windows' optional features.");
        }

        debug.EnableDebugLayer();

        // Like the debug layer, this is the process's: once on, devices made after check on the GPU too, as a device
        // can't be made once it is turned off again.
        if (checkOnGpu && debug.QueryInterface(out ComPtr<ID3D12Debug1> onGpu) >= 0)
        {
            onGpu.SetEnableGPUBasedValidation(true);
            onGpu.Dispose();
        }

        debug.Dispose();
    }

    // The GPU Windows ranks fastest that meets the floor, leaving out software devices; when none does, why the first
    // one didn't.
    private static (ComPtr<ID3D12Device> Device, GpuInfo Info) Fastest(D3D12Api d3d12, ComPtr<IDXGIFactory4> factory)
    {
        Check(factory.QueryInterface(out ComPtr<IDXGIFactory6> ranked), "rank the GPUs");
        try
        {
            string? firstFailure = null;
            for (uint i = 0; ; i++)
            {
                int found = ranked.EnumAdapterByGpuPreference(i, GpuPreference.HighPerformance, out ComPtr<IDXGIAdapter1> adapter);
                if (found == NotFound)
                {
                    break;
                }

                Check(found, "list the GPUs");
                string? failure = TryAdapter(d3d12, adapter, hardwareOnly: true, out var device, out var info);
                if (failure is null)
                {
                    return (device, info);
                }

                if (failure != Skipped)
                {
                    firstFailure ??= failure;
                }
            }

            throw new GpuStartException(firstFailure ?? "This machine has no GPU with a Direct3D 12 driver.");
        }
        finally
        {
            ranked.Dispose();
        }
    }

    // WARP, Windows' software device, which tests start on so they run the same on any Windows machine.
    private static (ComPtr<ID3D12Device> Device, GpuInfo Info) Warp(D3D12Api d3d12, ComPtr<IDXGIFactory4> factory)
    {
        Check(factory.EnumWarpAdapter(out ComPtr<IDXGIAdapter1> adapter), "find WARP");
        string? failure = TryAdapter(d3d12, adapter, hardwareOnly: false, out var device, out var info);
        return failure is null ? (device, info) : throw new GpuStartException(failure);
    }

    // Tries the device on one adapter and lets the adapter go: null when it meets the floor, Skipped when it's a
    // software device and only hardware was asked for, or the sentence saying what fell short.
    private static string? TryAdapter(D3D12Api d3d12, ComPtr<IDXGIAdapter1> adapter, bool hardwareOnly,
        out ComPtr<ID3D12Device> device, out GpuInfo info)
    {
        try
        {
            AdapterDesc1 desc = default;
            Check(adapter.GetDesc1(&desc), "describe a GPU");
            if (hardwareOnly && (desc.Flags & (uint)AdapterFlag.Software) != 0)
            {
                (device, info) = (default, default);
                return Skipped;
            }

            return TryDevice(d3d12, adapter, desc, out device, out info);
        }
        finally
        {
            adapter.Dispose();
        }
    }

    // Makes the device on one GPU and checks the floor: null when it meets it, or the sentence saying what fell short.
    private static string? TryDevice(D3D12Api d3d12, ComPtr<IDXGIAdapter1> adapter, in AdapterDesc1 desc,
        out ComPtr<ID3D12Device> device, out GpuInfo info)
    {
        info = default;
        if (d3d12.CreateDevice(adapter, D3DFeatureLevel.Level110, out device) < 0)
        {
            return "This GPU has no Direct3D 12 driver at feature level 11_0, which Super needs.";
        }

        string? shortfall = Shortfall(device);
        if (shortfall is not null)
        {
            device.Dispose();
            return shortfall;
        }

        info = Describe(device, desc) with { DriverVersion = D3D12Driver.DriverVersion(adapter) ?? "" };
        return null;
    }

    /// <summary>What the device lacks of the floor above feature level 11_0, as a sentence, or null when it has it all.</summary>
    private static string? Shortfall(ComPtr<ID3D12Device> device)
    {
        FeatureDataD3D12Options options = default;
        Check(device.CheckFeatureSupport(Silk.NET.Direct3D12.Feature.D3D12Options, &options, (uint)sizeof(FeatureDataD3D12Options)), "read the GPU's features");
        if (Shortfall(options.ResourceBindingTier, options.TypedUAVLoadAdditionalFormats) is { } lacking)
        {
            return lacking;
        }

        // The device answers with the highest model it has up to the one asked, and fails when it doesn't know the one
        // asked, so ask for 6.0, which every driver that has it knows.
        var model = new FeatureDataShaderModel { HighestShaderModel = D3DShaderModel.ShaderModel60 };
        if (device.CheckFeatureSupport(Silk.NET.Direct3D12.Feature.ShaderModel, &model, (uint)sizeof(FeatureDataShaderModel)) < 0)
        {
            model.HighestShaderModel = D3DShaderModel.ShaderModel51;
        }

        if (model.HighestShaderModel < D3DShaderModel.ShaderModel60)
        {
            int value = (int)model.HighestShaderModel;
            return $"This GPU's Direct3D 12 driver has shader model {value >> 4}.{value & 0xF}; Super needs 6.0.";
        }

        return null;
    }

    /// <summary>
    /// What a device with these options lacks of the floor, or null. Typed loads of more formats than the base set are
    /// part of it since the volumetric fog, whose passes are made as the renderer starts, reads a half-float image that
    /// compute wrote.
    /// </summary>
    internal static string? Shortfall(ResourceBindingTier tier, bool typedLoads)
    {
        if (tier < ResourceBindingTier.Tier2)
        {
            return $"This GPU's Direct3D 12 driver has resource binding tier {(int)tier}; Super needs tier 2.";
        }

        return typedLoads ? null : "This GPU's Direct3D 12 driver lacks TypedUAVLoadAdditionalFormats, reading images that shaders write, which Super needs.";
    }

    // The GPU's name, kind and memory, as its driver reports them: a software device is virtual, one sharing the
    // CPU's memory integrated.
    private static GpuInfo Describe(ComPtr<ID3D12Device> device, in AdapterDesc1 desc)
    {
        string name = D3D12Driver.Name(desc);
        var architecture = new FeatureDataArchitecture();
        device.CheckFeatureSupport(Silk.NET.Direct3D12.Feature.Architecture, &architecture, (uint)sizeof(FeatureDataArchitecture));
        var kind = (desc.Flags & (uint)AdapterFlag.Software) != 0 ? GpuKind.Virtual
            : architecture.UMA ? GpuKind.Integrated
            : GpuKind.Discrete;
        long memory = (long)(desc.DedicatedVideoMemory != 0 ? desc.DedicatedVideoMemory : desc.SharedSystemMemory);
        return new GpuInfo(name, kind, memory, CanTrace: false, GpuBackend.Direct3D12);
    }

    // What the device reports while it runs: the debug layer's messages when validating, and the memory the adapter
    // the device was made on has left.
    private static D3D12Health Health(ComPtr<ID3D12Device> device, ComPtr<IDXGIFactory4> factory, GpuInfo info, bool validating)
    {
        Check(factory.EnumAdapterByLuid(device.GetAdapterLuid(), out ComPtr<IDXGIAdapter3> adapter), "find the device's GPU");
        var validation = validating ? D3D12Validation.Listen(device) : null;
        return new D3D12Health(device, validation, adapter, info.MemoryBytes);
    }

    // The floor's typed loads cover storage images of two half floats.
    private static GpuAbilities Abilities(GpuInfo info) =>
        new(info, "ray tracing runs on Vulkan only", Multiview: false, GpuFormat.Rg16Float, MaterialTable: true)
        {
            IndirectFirstInstance = true,
        };

    /// <summary>Throws <see cref="GpuStartException"/> saying what failed when <paramref name="result"/> is a failure.</summary>
    public static void Check(int result, string doing)
    {
        if (result < 0)
        {
            throw new GpuStartException($"Direct3D 12 couldn't {doing} (0x{result:X8}).");
        }
    }
}
