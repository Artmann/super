using System.Numerics;
using Rendition;
using Rendition.Passes;

namespace Super.Tests;

/// <summary>A camera at the origin looking down -z, so a point's depth is minus its z.</summary>
public class PictureClustersTests
{
    private static readonly Matrix4x4 Look = Matrix4x4.Identity;

    // Only the two cells the depths read: M34 marks a perspective view and M43 holds its near plane.
    private static Matrix4x4 Perspective(float near) => new() { M34 = -1f, M43 = near };

    private static LocalLight Light(float z, float range) => new() { Position = new Vector3(0f, 0f, z), Range = range };

    [Fact]
    public void The_depths_span_every_lights_reach()
    {
        LocalLight[] lights = [Light(-10f, 3f), Light(-20f, 1f), Light(-2f, 0f)];

        var depths = PictureClusters.Depths(lights, [], Look, Perspective(0.5f));

        // The first reaches from 7 to 13 and the second from 19 to 21. The third has no range, so it lights nothing.
        Assert.Equal((7f, 21f, false), depths);
    }

    [Fact]
    public void A_light_reaching_behind_the_camera_starts_the_depths_at_the_near_plane()
    {
        var depths = PictureClusters.Depths([Light(-1f, 3f)], [], Look, Perspective(0.5f));

        Assert.Equal((0.5f, 4f, false), depths);
    }

    [Fact]
    public void The_depths_span_a_reflection_probes_box()
    {
        GpuReflectionProbe[] probes = [new() { BoxMin = new Vector4(-1f, -1f, -6f, 0f), BoxMax = new Vector4(1f, 1f, -4f, 0f) }];

        var depths = PictureClusters.Depths([Light(-5f, 0.5f)], probes, Look, Perspective(0.5f));

        Assert.Equal((4f, 6f, false), depths);
    }

    [Fact]
    public void With_nothing_to_span_the_depths_are_a_thin_slice_at_the_camera()
    {
        var depths = PictureClusters.Depths([], [], Look, Perspective(0.02f));

        Assert.Equal(0.05f, depths.Near);
        Assert.InRange(depths.Far, 0.0504f, 0.0506f);
    }

    [Fact]
    public void A_parallel_view_keeps_depths_behind_the_camera()
    {
        var parallel = new Matrix4x4 { M44 = 1f };

        Assert.Equal((-2f, 4f, true), PictureClusters.Depths([Light(-1f, 3f)], [], Look, parallel));
        Assert.Equal((0f, 0.01f, true), PictureClusters.Depths([], [], Look, parallel));
    }
}
