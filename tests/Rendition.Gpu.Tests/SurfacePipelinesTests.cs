using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition.Gpu.Tests;

// Which of the G-buffer's pipelines are built when, on a CountingGpu, which draws nothing, so these need no GPU.
public sealed class SurfacePipelinesTests
{
    [Theory]
    [InlineData(RenderEffects.None)]
    [InlineData(RenderEffects.HeightMaps)]
    [InlineData(RenderEffects.WearAndDirt | RenderEffects.Puddles)]
    public void The_first_frame_to_name_a_baked_area_builds_no_pipelines(RenderEffects off)
    {
        var gpu = new CountingGpu();
        using var resources = new ResourceTable(gpu, table: null);
        using var list = new SceneList(gpu, gpu.CreateGroupLayout([]), resources);
        var pipelines = new SurfacePipelines(list, (gpu.CreateShader("gbuffer.vert"), gpu.CreateShader("gbuffer_channels.vert")));
        pipelines.Add(new SurfaceShader(gpu.CreateShader("gbuffer.frag"), Channels: false, Moving: default));
        var unbaked = SurfaceCuts.Kept(off, namesBakes: false);
        pipelines.Use(unbaked);
        Assert.Equal(unbaked, pipelines.Current.Kept);
        int built = gpu.RenderPipelines;
        Assert.True(built > 0);

        var baked = SurfaceCuts.Kept(off, namesBakes: true);
        pipelines.Use(baked);

        Assert.Equal(baked, pipelines.Current.Kept);
        Assert.Equal(built, gpu.RenderPipelines);
    }
}
