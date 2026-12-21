using System.Numerics;

namespace Rendition;

/// <summary>The boxes of a frame's measured draws, which fit a long or flat model far closer than its ball does.</summary>
internal static class DrawBoxes
{
    /// <summary>
    /// The box round a draw's part, before the draw's transform: its middle and half its size, grown each way by as far
    /// as the draw swims and sways, as its ball is. False for a draw that has no box, or is always drawn.
    /// </summary>
    public static bool Box(this DrawBalls measured, int index, in DrawItem draw, out Vector3 center, out Vector3 half)
    {
        var part = measured.PartOf(draw);
        float radius = measured.Balls[index].W;
        center = part.Center;
        half = part.HalfSize;
        if (half == default || float.IsPositiveInfinity(radius))
        {
            return false;
        }

        // What the ball was grown by, in the model's units.
        half += new Vector3(MathF.Max(radius / measured.Scales[index] - part.Radius, 0f));
        return true;
    }
}
