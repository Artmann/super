using System.Numerics;
using Rendition.Vulkan;

namespace Rendition.Gpu.Tests;

// The renderer on a device that isn't Vulkan, as it runs in the browser: a CountingGpu, which draws nothing, so these
// need no GPU.
public sealed class NoVulkanTests
{
    private const int Size = 64;

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_renderer_without_Vulkan_draws_frames()
    {
        var gpu = new CountingGpu();
        var surface = gpu.CreateSurface(Size, Size);
        using var renderer = new Renderer(new RendererOptions
        {
            Surface = RendererSurface.On(new GpuStart(gpu, (_, _) => surface, 4096)),
            Width = Size,
            Height = Size,
        });
        var (vertices, indices) = TestMeshes.Cube();
        var material = renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(0.5f, 0.5f, 0.5f, 1f), Roughness = 0.8f });
        DrawItem[] draws = [renderer.Assets.CreateDrawItem(vertices, indices, material)];

        for (int frame = 0; frame < 3; frame++)
        {
            renderer.Render(View(), draws);
        }

        Assert.Equal(3, surface.Presented);
        Assert.Contains(Command.DrawIndexed, CountingGpu.Commands(gpu.LastFrame));
    }

    [Fact]
    public void A_pipeline_without_the_table_gets_default_textures()
    {
        var gpu = new CountingGpu();
        using var table = new ResourceTable(gpu, bindless: null);
        var pipeline = gpu.CreateRenderPipeline(new RenderPipelineDescription { VertexShader = gpu.CreateShader("x.vert"), Targets = [] });

        var group = table.GroupFor(pipeline, 1);

        var white = table.Textures.TextureAt(table.Defaults.White.Index).WholeView;
        Assert.Contains(gpu.Groups[group], bind => bind.Name == "baseColorTexture" && bind.View == white);
        Assert.Equal(group, table.GroupFor(pipeline, 1));
    }

    private static FrameView View() => new()
    {
        Width = Size,
        Height = Size,
        View = Matrix4x4.CreateLookAt(new Vector3(0, 0, 3), Vector3.Zero, Vector3.UnitY),
        Projection = Projection.PerspectiveInfiniteReversedZ(MathF.PI / 4f, 1f, 0.1f),
        CameraPosition = new Vector3(0, 0, 3),
        Lights = new[] { new DirectionalLight { Direction = Vector3.Normalize(new Vector3(0.3f, 0.5f, 0.8f)), Radiance = new Vector3(3f) } },
    };
}
