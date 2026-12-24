namespace Rendition;

/// <summary>Which joints of a skeleton are the bones of a human body, and giving it others than <see cref="Skeleton.Humanoid"/> finds.</summary>
public static class SkeletonHumanoid
{
    /// <summary>The same skeleton with these human bones, rather than the ones its joints' names give.</summary>
    public static Skeleton WithHumanoid(this Skeleton skeleton, HumanoidBones bones)
    {
        foreach (var (bone, joint) in bones.Found)
        {
            if (joint >= skeleton.Count)
            {
                throw new ArgumentException($"{bone} is joint {joint}, but the skeleton has {skeleton.Count} joints.", nameof(bones));
            }
        }

        return new Skeleton(skeleton.Names, skeleton.Parents, skeleton.Rest, skeleton.InverseBind, skeleton.RootTransform, skeleton.Bounds)
        {
            Sockets = skeleton.Sockets,
            Limits = skeleton.Limits,
            StoredHumanoid = bones,
            Morphs = skeleton.Morphs,
        };
    }

    /// <summary>The name of the joint that is a human bone.</summary>
    /// <exception cref="ArgumentException">The skeleton has no such bone.</exception>
    public static string NameOf(this Skeleton skeleton, HumanBone bone) => skeleton.Humanoid[bone] is >= 0 and var joint
        ? skeleton.Names[joint]
        : throw new ArgumentException(
            $"The skeleton has no {bone}. Name its joint in \"humanoid\" in the model's settings. It has: {string.Join(", ", skeleton.Names)}.", nameof(bone));
}
