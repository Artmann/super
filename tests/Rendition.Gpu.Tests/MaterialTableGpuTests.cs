using System.Runtime.InteropServices;
using Rendition.Gpu.D3D12;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition.Gpu.Tests;

/// <summary>
/// The material table each backend makes: a material's textures drawn through it, read past their edges the way the
/// slot they were added with says. Each test runs once on Vulkan and, on Windows, once on Direct3D 12.
/// </summary>
[Collection(DebugLayerCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class MaterialTableGpuTests(VulkanIfAny gpu)
{
    // Twelve pixels across uvs from -1 to 2, so pixels 0-3 read below 0, 4-7 inside and 8-11 past 1.
    private const int Width = 12;
    private const int Height = 4;

    private static readonly byte[] Red = [255, 0, 0, 255];
    private static readonly byte[] Blue = [0, 0, 255, 255];

    public static TheoryData<GpuBackend> Backends => GpuLayerBackendGpuTests.Backends;

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_repeating_texture_tiles_past_its_edges_and_a_clamped_one_smears_them(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        using var resources = new ResourceTable(device, TableOf(device));
        var repeat = resources.AddTexture(HalfAndHalf(device), TextureEdges.Repeat);
        var clamp = resources.AddTexture(HalfAndHalf(device), TextureEdges.Clamp);
        var material = resources.Materials.Add(new Material { Textures = new MaterialTextures { BaseColor = repeat, Surface = clamp } });
        using var pass = new FullscreenPass(device, "test_material.frag", [GpuFormat.Rgba8Unorm],
            layouts: [default, resources.Group.Layout]);

        byte[] repeated = Draw(device, pass, resources, material, surface: false);
        byte[] clamped = Draw(device, pass, resources, material, surface: true);

        // Pixel 2 reads at uv -0.375 and pixel 9 at 1.375. Repeating, those wrap to 0.625, blue, and 0.375, red.
        // Clamped, they stop at the edges: the left one red and the right one blue.
        Assert.Equal(Blue, Pixel(repeated, 2));
        Assert.Equal(Red, Pixel(repeated, 9));
        Assert.Equal(Red, Pixel(clamped, 2));
        Assert.Equal(Blue, Pixel(clamped, 9));
        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    [Fact]
    public void Stores_made_on_a_direct3d_12_start_have_the_material_table()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var window = new GlfwSurface(64);
        var start = BackendDevice.Start(window);
        var stores = new SceneStores(new RendererOptions { Surface = window.Surface, Width = 64, Height = 64 }, start);
        try
        {
            Assert.IsType<D3D12MaterialTable>(stores.Resources.Table);
            Assert.NotEqual(default, stores.Resources.Group.Group);
        }
        finally
        {
            start.Unclaimed?.Dispose();
            stores.DisposeStores();
        }
    }

    // The table the renderer makes on the device's backend.
    private static IMaterialTable TableOf(GpuDevice device) => device switch
    {
        VulkanGpu vulkan => new BindlessSet(vulkan),
        D3D12Gpu d3d12 => new D3D12MaterialTable(d3d12),
        _ => throw new ArgumentException($"{device.GetType().Name} has no material table.", nameof(device)),
    };

    // Four texels across, the left two red and the right two blue, read nearest so each pixel is one or the other.
    private static GpuTexture HalfAndHalf(GpuDevice device)
    {
        byte[] texels = [.. Red, .. Red, .. Blue, .. Blue];
        return new GpuTexture(device, new TextureData
        {
            Width = 4,
            Height = 1,
            Kind = TextureKind.Linear,
            Filter = TextureFilter.Nearest,
            Mips = [texels],
        });
    }

    private static byte[] Draw(GpuDevice device, FullscreenPass pass, ResourceTable resources, MaterialHandle material, bool surface)
    {
        var target = device.CreateTexture(new TextureDescription(Width, Height, GpuFormat.Rgba8Unorm,
            TextureUsage.RenderTarget | TextureUsage.CopySource));
        var view = device.CreateView(target, default);
        uint[] constants = [(uint)material.Index, surface ? 1u : 0u];
        device.Queue.SubmitNow(commands => pass.Record(commands, [new ColorTarget(view, LoadOp.DontCare, default)],
            [default, resources.Group.Group], MemoryMarshal.AsBytes<uint>(constants)));
        byte[] rows = GpuLayerBackendGpuTests.ReadRows(device, new TextureCopy(target, 0, 0, 0, Width, Height, 0, 1));
        device.Destroy(target);
        return rows;
    }

    // A pixel of the second row.
    private static byte[] Pixel(byte[] rows, int x) => rows.AsSpan(256 + x * 4, 4).ToArray();
}
