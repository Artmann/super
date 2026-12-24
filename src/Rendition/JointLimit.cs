using System.Numerics;

namespace Rendition;

/// <summary>Rest-relative cone and signed twist interval in radians. A zero cone is a hinge.</summary>
public readonly record struct JointLimit(int Joint, Vector3 Axis, float Swing, float Min, float Max)
{
    public Quaternion Clamp(Quaternion rest, Quaternion rotation)
    {
        var relative = Quaternion.Normalize(Quaternion.Inverse(rest) * rotation);
        if (relative.W < 0)
        {
            relative = -relative;
        }

        var axis = Vector3.Normalize(Axis);
        float projection = Vector3.Dot(new Vector3(relative.X, relative.Y, relative.Z), axis);
        float angle = 2 * MathF.Atan2(projection, relative.W);
        var twist = Quaternion.CreateFromAxisAngle(axis, angle);
        var swing = relative * Quaternion.Conjugate(twist);
        float arc = 2 * MathF.Acos(Math.Clamp(swing.W, 0, 1));
        if (arc > Swing)
        {
            swing = Quaternion.Slerp(Quaternion.Identity, swing, Swing / arc);
        }

        return Quaternion.Normalize(rest * swing * Quaternion.CreateFromAxisAngle(axis, Math.Clamp(angle, Min, Max)));
    }
}
