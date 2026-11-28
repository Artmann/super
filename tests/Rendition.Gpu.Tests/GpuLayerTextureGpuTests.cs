using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Tests;

/// <summary>Textures and views the GPU layer makes itself, rather than adopts.</summary>
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class GpuLayerTextureGpuTests(GpuFixture gpu)
{
    private const int Size = 4;
    private const TextureUsage Drawn = TextureUsage.RenderTarget | TextureUsage.CopySource;
    private static readonly Vector4 Red = new(1f, 0f, 0f, 1f);
    private static readonly Vector4 Green = new(0f, 1f, 0f, 1f);

    [Fact]
    public void A_texture_the_layer_made_is_drawn_to_and_read_back()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        using var pass = new FullscreenPass(device, "solid_color.frag", [GpuFormat.Rgba8Unorm]);
        var texture = device.CreateTexture(new TextureDescription(Size, Size, GpuFormat.Rgba8Unorm, Drawn));

        Fill(device, pass, device.CreateView(texture, default), Green);

        byte[] pixels = Read(device, texture, Size);
        for (int i = 0; i < Size * Size; i++)
        {
            Assert.Equal([0, 255, 0, 255], pixels.AsSpan(i * 4, 4).ToArray());
        }

        device.Destroy(texture);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_view_of_one_layer_draws_only_that_layer()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        using var pass = new FullscreenPass(device, "solid_color.frag", [GpuFormat.Rgba8Unorm]);
        var texture = device.CreateTexture(new TextureDescription(Size, Size, GpuFormat.Rgba8Unorm, Drawn) { Layers = 2 });

        Fill(device, pass, device.CreateView(texture, new ViewDescription(BaseLayer: 0, Layers: 1)), Red);
        Fill(device, pass, device.CreateView(texture, new ViewDescription(BaseLayer: 1, Layers: 1)), Green);

        Assert.Equal([255, 0, 0, 255], Read(device, texture, Size, layer: 0).Take(4));
        Assert.Equal([0, 255, 0, 255], Read(device, texture, Size, layer: 1).Take(4));
        device.Destroy(texture);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_view_of_one_mip_is_that_mips_size()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        using var pass = new FullscreenPass(device, "solid_color.frag", [GpuFormat.Rgba8Unorm]);
        var texture = device.CreateTexture(new TextureDescription(Size * 2, Size * 2, GpuFormat.Rgba8Unorm, Drawn) { Mips = 2 });

        Fill(device, pass, device.CreateView(texture, new ViewDescription(BaseMip: 1, Mips: 1)), Green);

        // A pass as big as the whole texture would cover more than mip 1 has, which validation reports.
        byte[] pixels = Read(device, texture, Size, mip: 1);
        Assert.Equal([0, 255, 0, 255], pixels.AsSpan(pixels.Length - 4).ToArray());
        device.Destroy(texture);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_new_texture_can_be_sampled_before_anything_draws_to_it()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        using var pass = new FullscreenPass(device, "bloom_down.frag", [GpuFormat.Rgba8Unorm]);
        var source = device.CreateTexture(new TextureDescription(Size * 2, Size * 2, GpuFormat.Rgba8Unorm, TextureUsage.None));
        var target = device.CreateTexture(new TextureDescription(Size, Size, GpuFormat.Rgba8Unorm, Drawn));
        var sampler = device.CreateSampler(new SamplerDescription(SamplerFilter.Linear));
        var group = device.CreateBindGroup(pass.Pipeline, 0, [Bind.Image("sourceTexture", device.CreateView(source, default), sampler)]);
        var commands = new CommandList();
        pass.Record(commands, [new ColorTarget(device.CreateView(target, default), LoadOp.DontCare, default)], [group], []);

        // The source has never been written, so what it holds is undefined; only how it was left matters here.
        gpu.Context.SubmitAndWait(cmd => device.Bridge.Play(commands, cmd));

        device.Destroy(group);
        device.Destroy(source);
        device.Destroy(target);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Binding_a_view_of_a_destroyed_texture_throws()
    {
        using var device = new VulkanGpu(gpu.Context);
        using var pass = new FullscreenPass(device, "bloom_down.frag", [GpuFormat.Rgba8Unorm]);
        var texture = device.CreateTexture(new TextureDescription(Size, Size, GpuFormat.Rgba8Unorm, TextureUsage.None));
        var view = device.CreateView(texture, default);
        var sampler = device.CreateSampler(new SamplerDescription(SamplerFilter.Linear));

        device.Destroy(texture);

        var error = Assert.Throws<KeyNotFoundException>(() => device.CreateBindGroup(pass.Pipeline, 0, [Bind.Image("sourceTexture", view, sampler)]));
        Assert.Equal($"Id {view.Value} is not in use.", error.Message);
    }

    private void Fill(VulkanGpu device, FullscreenPass pass, ViewId view, Vector4 color)
    {
        var commands = new CommandList();
        pass.Record(commands, [new ColorTarget(view, LoadOp.DontCare, default)], [], MemoryMarshal.AsBytes(new ReadOnlySpan<Vector4>(in color)));
        gpu.Context.SubmitAndWait(cmd => device.Bridge.Play(commands, cmd));
    }

    private byte[] Read(VulkanGpu device, TextureId texture, int size, uint mip = 0, uint layer = 0) =>
        LayerImages.Read(gpu.Context, device.Bridge.ImageOf(texture), new Extent2D((uint)size, (uint)size), mip, layer);
}
