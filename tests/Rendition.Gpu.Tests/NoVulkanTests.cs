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

    // Enough draws that another core measures them while the light probes are planned.
    [Fact]
    [Trait("Speed", "Slow")]
    public void A_frame_of_thousands_of_draws_draws_only_those_in_view()
    {
        var gpu = new CountingGpu();
        var surface = gpu.CreateSurface(Size, Size);
        using var renderer = new Renderer(new RendererOptions
        {
            Surface = RendererSurface.On(new GpuStart(gpu, (_, _) => surface, 4096)),
            Width = Size,
            Height = Size,
        });
        renderer.Settings.MeasureGpu = true;
        var (vertices, indices) = TestMeshes.Cube();
        var cube = renderer.Assets.CreateDrawItem(vertices, indices, renderer.Assets.CreateMaterial(new Material()));
        // The camera is at 3 along z and looks at the origin, so every third cube is behind it.
        DrawItem[] draws = [.. Enumerable.Range(0, 3000).Select(i => cube with { Transform = Matrix4x4.CreateTranslation(0f, 0f, i % 3 == 0 ? 50f : 0f) })];

        renderer.Render(View(), draws);

        Assert.Equal(2000 * indices.Length / 3, renderer.Stats.DrawnTriangles.Camera);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_shader_made_while_playing_that_direct3d12_cant_run_keeps_auto_on_vulkan()
    {
        string folder = Path.Combine(Path.GetTempPath(), "super-run-time-shader-" + Guid.NewGuid().ToString("N"));
        try
        {
            // Vulkan failed on this GPU before, so auto started on Direct3D 12.
            var driver = new GpuDriver("NVIDIA GeForce RTX 4070", "32.0.15.6094");
            new BackendRecord(driver.Name, driver.Version, BackendState.Failed, "its device was lost").Write(folder);
            var history = new BackendHistory(folder, driver, BackendRecord.Read(folder));
            using var renderer = OnDirect3D12("graph.frag", history);

            var error = Assert.Throws<NotSupportedException>(() => renderer.Assets.CreateSurfaceShader(SpirvHeader(), "graph.frag"));

            Assert.Equal(
                "Direct3D 12 can't run surface shaders a game makes while it plays, such as material graphs, so the next start "
                + "draws with Vulkan. 'graph.frag' has no DXIL built from it.",
                error.Message);
            Assert.Equal(BackendState.VulkanOnly, BackendRecord.Read(folder)?.State);
            Assert.Equal([GpuBackend.Vulkan, GpuBackend.Direct3D12],
                GpuChoice.Order(GpuBackend.Auto, isWindows: true, BackendRecord.Read(folder), driver));
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_shader_made_while_playing_on_direct3d12_asked_for_by_name_says_to_use_vulkan()
    {
        using var renderer = OnDirect3D12("graph.frag", history: null);

        var error = Assert.Throws<NotSupportedException>(() => renderer.Assets.CreateSurfaceShader(SpirvHeader(), "graph.frag"));

        Assert.Equal(
            "Direct3D 12 can't run surface shaders a game makes while it plays, such as material graphs; draw this game with "
            + "Vulkan (--gpu vulkan). 'graph.frag' has no DXIL built from it.",
            error.Message);
    }

    [Fact]
    public void Direct3d12_runs_a_games_compute_dispatches()
    {
        using var renderer = OnDirect3D12("unused.frag", history: null);

        Assert.NotNull(renderer.FrameParts.FrameStages.GameCompute);
    }

    // A renderer on a device that says it is Direct3D 12 and can't make the shader named unbuilt from code.
    private static Renderer OnDirect3D12(string unbuilt, BackendHistory? history)
    {
        var gpu = new CountingGpu(GpuBackend.Direct3D12);
        gpu.Unbuilt.Add(unbuilt);
        var surface = gpu.CreateSurface(Size, Size);
        return new Renderer(new RendererOptions
        {
            Surface = RendererSurface.On(new GpuStart(gpu, (_, _) => surface, 4096)),
            Width = Size,
            Height = Size,
            History = history,
        });
    }

    // The five words SPIR-V starts with, which is all the renderer checks before the device makes the shader.
    private static byte[] SpirvHeader()
    {
        var words = new uint[] { 0x07230203, 0x00010000, 0, 1, 0 };
        var bytes = new byte[words.Length * sizeof(uint)];
        Buffer.BlockCopy(words, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    [Fact]
    public void A_pipeline_without_the_table_gets_default_textures()
    {
        var gpu = new CountingGpu();
        using var table = new ResourceTable(gpu, table: null);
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
