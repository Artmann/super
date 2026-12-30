using System.Numerics;

namespace Rendition.Gpu.Tests;

/// <summary>The light probes drawn a cube face a pass, as on a GPU without multiview.</summary>
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class LiveProbeFacePassTests(GpuFixture shared) : LiveProbeTestBase(shared)
{
    // The browser has no multiview, so each face is drawn in a pass of its own, and the probes must see the same.
    [Fact]
    public void Drawn_a_face_a_pass_the_red_wall_tints_the_probe_as_much_as_in_one_pass()
    {
        var point = new Vector3(0.7f, 0.3f, 0f);
        var (once, _) = Settled(false, gpu => ProbeScenes.RedWall(gpu, lightIsSpot: false), point, Vector3.UnitX);
        var (faces, _) = Settled(false, gpu => ProbeScenes.RedWall(gpu, lightIsSpot: false), point, Vector3.UnitX, multiview: false);

        Assert.True(faces.X > 0.01f && faces.X > 2f * faces.Y, $"A face a pass the red wall gave {faces}.");
        Assert.True(Vector3.Distance(once, faces) < 0.02f * once.Length(), $"In one pass {once}, a face a pass {faces}.");
    }

    // Hamlet in the browser ran out of room for copies: each face wrote the scene's copies again.
    [Fact]
    public void Drawn_a_face_a_pass_a_scene_of_many_draws_fits_in_the_copies_it_made_room_for()
    {
        var (sample, _) = Settled(false, gpu => ProbeScenes.Pebbles(ProbeScenes.RedWall(gpu, lightIsSpot: false), 1500), new Vector3(0.7f, 0.3f, 0f), Vector3.UnitX, multiview: false);

        Assert.True(sample.X > 0.01f, $"The probe read {sample}.");
    }
}
