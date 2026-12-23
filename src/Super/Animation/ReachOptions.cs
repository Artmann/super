using System.Numerics;

namespace Super;

/// <summary>Model-space bend hint and desired end orientation. Stretch is the allowed extra fraction of each bone's length.</summary>
public readonly record struct ReachOptions(Vector3? Pole = null, Quaternion? EndRotation = null, float Stretch = 0)
{
    internal void Check()
    {
        if (Pole is { } pole && !float.IsFinite(pole.LengthSquared()) ||
            EndRotation is { } turn && (!float.IsFinite(turn.LengthSquared()) || turn.LengthSquared() < 1e-12f) ||
            !float.IsFinite(Stretch) || Stretch < 0)
        {
            throw new ArgumentException("A reach needs a finite pole, a valid rotation and nonnegative stretch.");
        }
    }

    internal ReachOptions InSkeleton(Matrix4x4 inverse, Quaternion root) => new(
        Pole is { } pole ? Vector3.Transform(pole, inverse) : null,
        EndRotation is { } turn ? Quaternion.Normalize(Quaternion.Inverse(root) * turn) : null, Stretch);
}

/// <summary>Targets shared by hands, feet and held items.</summary>
public static class HandIk
{
    /// <summary>Match the off hand to an item's socket, expressed in the character's model space.</summary>
    public static void Grip(this AnimationPose pose, Limb hand, Matrix4x4 socket, Vector3? pole = null, float weight = 1)
    {
        if (!Matrix4x4.Decompose(socket, out _, out var rotation, out var position))
        {
            throw new ArgumentException("The socket needs a position and rotation.", nameof(socket));
        }

        pose.Reach(hand, position, new ReachOptions(pole, rotation), weight);
    }
}
