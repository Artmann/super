using System.Numerics;
using Rendition.Passes;

namespace Rendition;

/// <summary>
/// The depths a picture camera's light clusters span: from the nearest to the furthest any of the frame's point and
/// spot lights, or any reflection probe's box, reaches in its view. No GPU here, so it can be tested on its own.
/// </summary>
internal static class PictureClusters
{
    // The nearest a perspective view's first slice starts, as LocalLights has it.
    private const float NearestSlice = 0.05f;

    /// <summary>
    /// The nearest and furthest depth, and whether the view is parallel, so the slices are even. Lights with no range
    /// light nothing and are left out. With nothing to span, the depths are a thin slice at the camera.
    /// </summary>
    public static (float Near, float Far, bool Parallel) Depths(
        ReadOnlySpan<LocalLight> lights, ReadOnlySpan<GpuReflectionProbe> probes, in Matrix4x4 view, in Matrix4x4 projection)
    {
        float nearest = float.MaxValue;
        float furthest = float.MinValue;
        foreach (ref readonly var light in lights)
        {
            if (light.Range <= 0f)
            {
                continue;
            }

            float depth = -Vector3.Transform(light.Position, view).Z;
            nearest = MathF.Min(nearest, depth - light.Range);
            furthest = MathF.Max(furthest, depth + light.Range);
        }

        foreach (ref readonly var probe in probes)
        {
            Span(probe, view, ref nearest, ref furthest);
        }

        bool parallel = projection.M34 == 0f;
        if (nearest > furthest)
        {
            (nearest, furthest) = (0f, 0f);
        }

        if (parallel)
        {
            return (nearest, MathF.Max(furthest, nearest + 0.01f), true);
        }

        float near = MathF.Max(MathF.Max(nearest, projection.M43), NearestSlice);
        return (near, MathF.Max(furthest, near * 1.01f), false);
    }

    // Widens the depths to hold every corner of a probe's box.
    private static void Span(in GpuReflectionProbe probe, in Matrix4x4 view, ref float nearest, ref float furthest)
    {
        for (int corner = 0; corner < 8; corner++)
        {
            var point = new Vector3(
                (corner & 1) == 0 ? probe.BoxMin.X : probe.BoxMax.X,
                (corner & 2) == 0 ? probe.BoxMin.Y : probe.BoxMax.Y,
                (corner & 4) == 0 ? probe.BoxMin.Z : probe.BoxMax.Z);
            float depth = -Vector3.Transform(point, view).Z;
            nearest = MathF.Min(nearest, depth);
            furthest = MathF.Max(furthest, depth);
        }
    }
}
