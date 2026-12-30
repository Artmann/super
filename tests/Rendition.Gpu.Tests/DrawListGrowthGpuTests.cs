using System.Numerics;
using System.Runtime.CompilerServices;
using Rendition.Passes;

namespace Rendition.Gpu.Tests;

// The lists a frame picks its draws into are kept, and grow by doubling, so a scene that gains a draw each frame doesn't
// make them again each frame.
[Collection(GpuAloneCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class DrawListGrowthGpuTests
{
    private const int Start = 200;
    private const int Frames = 64;

    [Fact]
    public void A_scene_that_gains_a_draw_each_frame_grows_its_draw_lists_only_now_and_then()
    {
        // A renderer of its own, so no earlier test has grown its lists past what this one needs.
        using var gpu = new GpuFixture(disableRayTracing: true);
        var (vertices, indices) = TestMeshes.Quad();
        var quad = gpu.Renderer.Assets.CreateDrawItem(vertices, indices, gpu.Matte);
        var draws = new DrawItem[Start + Frames];
        for (int i = 0; i < draws.Length; i++)
        {
            draws[i] = quad with { Transform = Matrix4x4.CreateScale(0.05f) * Matrix4x4.CreateTranslation(i % 20 * 0.1f - 1f, i / 20 * 0.1f - 0.7f, 0f) };
        }

        // A sun that casts a shadow, for the cascades' lists, and a mirror below the camera, for the mirror's.
        var view = gpu.View(DebugView.None);
        DirectionalLight[] suns = [new DirectionalLight { Direction = Vector3.Normalize(new Vector3(-1f, -1f, -1f)), Radiance = new Vector3(2f), CastsShadow = true }];
        view.Lights = suns;
        view.Shadows = new ShadowSettings { Radius = 8f, Cascades = ShadowPass.MaxCascades };
        view.Extras.ReflectionPlane = new ReflectionPlane(-1f);

        for (int frame = 0; frame < 20; frame++)
        {
            gpu.Renderer.Render(view, draws.AsSpan(0, Start));
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 1; frame <= Frames; frame++)
        {
            gpu.Renderer.Render(view, draws.AsSpan(0, Start + frame));
        }

        long growing = GC.GetAllocatedBytesForCurrentThread() - before;

        // As many frames at the last size, so what a frame allocates besides the lists is left out.
        before = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < Frames; frame++)
        {
            gpu.Renderer.Render(view, draws);
        }

        long steady = GC.GetAllocatedBytesForCurrentThread() - before;

        // One set of lists for the last frame: the camera's, each sun cascade's and the mirror's, with room for two of
        // each draw.
        long oneSet = (ShadowPass.MaxCascades + 2L) * 2 * draws.Length * Unsafe.SizeOf<DrawItem>();
        long lists = growing - steady;
        Assert.True(lists < 3 * oneSet, $"{Frames} growing frames allocated {lists} bytes more than steady ones, against {oneSet} for one set of lists.");
        Assert.Equal(0, gpu.ValidationErrors);
    }
}
