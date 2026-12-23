using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// A chain of joints that turns together to look at something, such as the neck and the head, for
/// <see cref="AnimationPose.Look(Gaze, Vector3, float, float)"/>. The last joint is the one that looks, along
/// <see cref="Forward"/>.
/// </summary>
public sealed class Gaze
{
    /// <summary>
    /// Names the chain in the rig: from the top, such as the chest, down to the joint that looks, such as the head,
    /// each under the one before. <paramref name="forward"/> is the way that last joint looks, in its own space;
    /// without it, it looks the way the model faces, +z, when the skeleton is at rest.
    /// </summary>
    public Gaze(Rig rig, string[] joints, Vector3? forward = null, float[]? weights = null)
    {
        Rig = rig;
        Joints = Find(rig.Skeleton, joints, forward);
        if (weights is not null)
        {
            if (weights.Length != joints.Length || weights.Any(w => !float.IsFinite(w) || w < 0) ||
                !(weights.Sum() > 0) || !float.IsFinite(weights.Sum()))
            {
                throw new ArgumentException("Give each joint a nonnegative share and at least one a positive share.", nameof(weights));
            }

            float left = 0;
            for (int i = weights.Length - 1; i >= 0; i--)
            {
                left += weights[i];
                Joints.Shares[i] = left == 0 ? 0 : weights[i] / left;
            }
        }
    }

    public Rig Rig { get; }

    /// <summary>The way the last joint looks, in its own space.</summary>
    public Vector3 Forward => Joints.Forward;

    /// <summary>The joints by number, one set per gaze, so a pose tells one look from another.</summary>
    internal GazeJoints Joints { get; }

    private static GazeJoints Find(Skeleton skeleton, string[] joints, Vector3? forward)
    {
        if (joints.Length == 0)
        {
            throw new ArgumentException("A gaze needs at least one joint: the one that looks, such as the head.", nameof(joints));
        }

        var chain = new int[joints.Length];
        for (int i = 0; i < joints.Length; i++)
        {
            chain[i] = skeleton.IndexOf(joints[i]);
            if (chain[i] < 0)
            {
                throw new ArgumentException($"The rig has no joint called {joints[i]}. It has: {string.Join(", ", skeleton.Names)}.", nameof(joints));
            }

            if (i > 0 && !Limb.IsUnder(skeleton.Parents, chain[i], chain[i - 1]))
            {
                throw new ArgumentException($"A gaze's joints must each be under the one before, but {joints[i]} isn't under {joints[i - 1]}.", nameof(joints));
            }
        }

        var looking = forward ?? RestForward(skeleton, chain[^1]);
        if (!float.IsFinite(looking.X + looking.Y + looking.Z) || looking.LengthSquared() < 1e-12f)
        {
            throw new ArgumentException($"A gaze's forward must be a direction, not {looking}.", nameof(forward));
        }

        return new GazeJoints(chain, Vector3.Normalize(looking));
    }

    // The model's +z, which is the way it faces, in the joint's own space when the skeleton is at rest.
    private static Vector3 RestForward(Skeleton skeleton, int joint)
    {
        var turned = Quaternion.Identity;
        for (int i = joint; i >= 0; i = skeleton.Parents[i])
        {
            turned = skeleton.Rest[i].Rotation * turned;
        }

        Matrix4x4.Decompose(skeleton.RootTransform, out _, out var rootTurn, out _);
        var inSkeleton = Vector3.Transform(Vector3.UnitZ, Quaternion.Inverse(rootTurn));
        return Vector3.Transform(inSkeleton, Quaternion.Inverse(Quaternion.Normalize(turned)));
    }
}

/// <summary>
/// A gaze's joints by number, top first, and the way the last one looks in its own space. It's a class, one per
/// <see cref="Gaze"/>, so a look is told from another by which gaze made it.
/// </summary>
internal sealed class GazeJoints(int[] chain, Vector3 forward)
{
    public int[] Chain => chain;

    public float[] Shares { get; } = [.. Enumerable.Range(0, chain.Length).Select(i => 1f / (chain.Length - i))];

    public Vector3 Forward => forward;
}
