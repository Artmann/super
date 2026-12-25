using System.Numerics;

namespace Rendition;

/// <summary>Giving a skeleton joint limits and morph targets.</summary>
public static class SkeletonParts
{
    /// <summary>The same skeleton with these rotation limits.</summary>
    public static Skeleton WithLimits(this Skeleton skeleton, JointLimit[] limits)
    {
        foreach (var limit in limits)
        {
            if ((uint)limit.Joint >= skeleton.Count || !(limit.Axis.LengthSquared() > 0) || !float.IsFinite(limit.Axis.LengthSquared()) ||
                !(limit.Swing >= 0 && limit.Swing <= MathF.PI && limit.Min >= -MathF.PI && limit.Min <= limit.Max && limit.Max <= MathF.PI))
            {
                throw new ArgumentException("Invalid joint, axis or angular range.", nameof(limits));
            }
        }

        return Copy(skeleton, limits, skeleton.Morphs);
    }

    /// <summary>The same skeleton for a model with these morph targets.</summary>
    public static Skeleton WithMorphs(this Skeleton skeleton, string[] names) => Copy(skeleton, skeleton.Limits, names);

    private static Skeleton Copy(Skeleton skeleton, JointLimit[] limits, string[] morphs) =>
        new(skeleton.Names, skeleton.Parents, skeleton.Rest, skeleton.InverseBind, skeleton.RootTransform, skeleton.Bounds)
        {
            Sockets = skeleton.Sockets,
            Limits = limits,
            StoredHumanoid = skeleton.StoredHumanoid,
            Morphs = morphs,
        };
}
