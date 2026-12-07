using System.Numerics;
using System.Runtime.CompilerServices;
using Rendition.Passes;

namespace Rendition.Gpu.Tests;

// The lists a frame picks its draws into are kept, and grow by doubling, so a scene that gains a draw each frame doesn't
// make them again each frame.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class DrawListGrowthGpuTests(GpuFixture gpu)
{
    private const int Start = 200;
    private const int Frames = 64;

    [Fact]
    public void A_scene_that_gains_a_draw_each_frame_grows_its_draw_lists_only_now_and_then()
    {
        int errors = gpu.ValidationErrors;
        var (vertices, indices) = TestMeshes.Quad();
        var quad = gpu.Renderer.Assets.CreateDrawItem(vertices, indices, gpu.Matte);
        try
        {
            var draws = new DrawItem[Start + Frames];
            for (int i = 0; i < draws.Length; i++)
            {
                draws[i] = quad with { Transform = Matrix4x4.CreateScale(0.05f) * Matrix4x4.CreateTranslation(i % 20 * 0.1f - 1f, i / 20 * 0.1f - 0.7f, 0f) };
            }

            var view = gpu.View(DebugView.None);
            DirectionalLight[] suns = [new DirectionalLight { Direction = Vector3.Normalize(new Vector3(-1f, -1f, -1f)), Radiance = new Vector3(2f), CastsShadow = true }];
            view.Lights = suns;
            // Warm up at the starting size, so everything that grows to a frame's size has grown.
            for (int frame = 0; frame < 20; frame++)
            {
                gpu.Renderer.Render(view, draws.AsSpan(0, Start));
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int frame = 1; frame <= Frames; frame++)
            {
                gpu.Renderer.Render(view, draws.AsSpan(0, Start + frame));
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            // One set of lists for the last frame: each sun cascade's and the camera's, with room for two of each draw.
            long oneSet = (ShadowPass.MaxCascades + 1L) * 2 * draws.Length * Unsafe.SizeOf<DrawItem>();
            Assert.True(allocated < 3 * oneSet, $"{Frames} growing frames allocated {allocated} bytes, against {oneSet} for one set of lists.");
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(quad.Mesh);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }
}
