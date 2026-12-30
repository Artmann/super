using System.Numerics;

namespace Rendition.Gpu.Tests;

/// <summary>A frame with settled light probes allocates nothing for them.</summary>
[Collection(GpuAloneCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class LiveProbeAllocationTests(GpuFixture shared) : LiveProbeTestBase(shared)
{
    [Fact]
    public void A_settled_traced_frame_allocates_no_more_than_one_with_probes_off()
    {
        const int Frames = 60;
        using var probes = Open(traced: true);
        var gpu = probes.Gpu;
        var scene = probes.Scene(gpu => ProbeScenes.RedWall(gpu, lightIsSpot: false));
        Settle(gpu, scene);

        long withProbes = Allocated(RenderEffects.None);
        long without = Allocated(RenderEffects.LightProbes);

        Assert.True(withProbes <= without, $"{Frames} frames allocated {withProbes} bytes with probes, {without} without.");
        Assert.Equal(0, probes.NewValidationErrors);

        long Allocated(RenderEffects off)
        {
            var view = View(scene, Vector3.Zero);
            view.Off = off;
            // Warm up, so lists that grow to the frame's size have grown, and the top-level structure is built.
            for (int frame = 0; frame < 20; frame++)
            {
                gpu.Renderer.Render(view, scene.Draws);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int frame = 0; frame < Frames; frame++)
            {
                gpu.Renderer.Render(view, scene.Draws);
            }

            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }
}
