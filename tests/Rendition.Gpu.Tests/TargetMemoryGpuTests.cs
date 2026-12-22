using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Tests;

/// <summary>Targets no effect reads take no memory, come when an effect needs them, and empty memory goes back.</summary>
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
[Trait("Speed", "Slow")]
public sealed class TargetMemoryGpuTests
{
    private const RenderEffects Readers = RenderEffects.AntiAliasing | RenderEffects.Reflections | RenderEffects.ScreenBounce;

    [Fact]
    public void Targets_are_made_when_an_effect_first_reads_them()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var targets = gpu.Renderer.FrameParts.FrameTargets;
        gpu.RenderOneFrame(off: Readers);
        Assert.Equal(1u, targets.Main.GBuffer.Picture.Resolved.Extent.Width);
        Assert.Equal(1u, targets.Main.GBuffer.Picture.History.Extent.Width);
        Assert.Equal(1u, targets.Main.GBuffer.Lighting.Traced.Extent.Width);

        // A frame with nothing in its scene leaves the effects out by itself.
        gpu.RenderOneFrame();
        Assert.Equal(1u, targets.Main.GBuffer.Picture.Resolved.Extent.Width);

        var (vertices, indices) = TestMeshes.Cube();
        gpu.RenderOneFrame([gpu.Renderer.Assets.CreateDrawItem(vertices, indices, gpu.Matte)]);
        var made = targets.Main.GBuffer;
        Assert.Equal(made.Extent.Width, made.Picture.Resolved.Extent.Width);
        Assert.Equal(made.Extent.Width, made.Picture.History.Extent.Width);

        // Switching them off again keeps what was made.
        gpu.RenderOneFrame(off: Readers);
        Assert.Same(made, targets.Main.GBuffer);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void Blurred_scatter_is_made_by_the_first_subsurface_material()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var targets = gpu.Renderer.FrameParts.FrameTargets;
        gpu.RenderOneFrame();
        Assert.Null(targets.Main.GBuffer.ScatterBlurred);

        gpu.Renderer.Assets.CreateMaterial(new Material { Subsurface = new Subsurface { Radius = 0.02f } });
        gpu.RenderOneFrame();
        gpu.RenderOneFrame();
        Assert.NotNull(targets.Main.GBuffer.ScatterBlurred);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void Empty_blocks_go_back_to_the_device_but_one()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var memory = gpu.Context.Memory;
        ulong before = memory.ReservedBytes;
        GpuBuffer[] Fill() => [.. Enumerable.Range(0, 24).Select(_ => GpuBuffer.CreateHostVisible(gpu.Context, GpuMemory.LargestShared, BufferUsageFlags.TransferSrcBit))];
        void Free(GpuBuffer[] buffers) => Array.ForEach(buffers, buffer => buffer.Dispose());

        Free(Fill());
        Assert.InRange(memory.ReservedBytes, before, before + GpuMemory.BlockSize);

        // The places the blocks left are taken again.
        Free(Fill());
        Assert.InRange(memory.ReservedBytes, before, before + GpuMemory.BlockSize);
    }
}
