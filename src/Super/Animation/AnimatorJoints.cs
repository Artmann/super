using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// An animator's joints in the model, worked out when first asked for: as of the tick, which Update, physics and sound
/// see, and a set ahead of it, as the skinned model is drawn between ticks.
/// </summary>
internal sealed class AnimatorJoints(Skeleton skeleton, AnimationPose pose)
{
    private readonly PoseJointCache _tick = new(skeleton, (_, locals, scratch) => pose.Evaluate(0f, locals, scratch, 1f));
    private readonly PoseJointCache _drawn = new(skeleton, (ahead, locals, scratch) => pose.Evaluate(ahead, locals, scratch));

    // A posed entity has no animator to keep its joints, so they're kept here for as long as its pose lives.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<AnimationPose, AnimatorJoints> OfPoses = [];

    /// <summary>
    /// Where a pose puts the joints in the model, for a <see cref="Posed"/> entity. They're worked out again whenever
    /// the layers or the joints change.
    /// </summary>
    internal static AnimatorJoints Of(AnimationPose pose) => OfPoses.GetValue(pose, static pose => new AnimatorJoints(pose.Rig.Skeleton, pose));

    internal Skeleton Skeleton => skeleton;

    /// <summary>A joint <paramref name="ahead"/> seconds past the last tick, or as of the tick when that's null.</summary>
    internal Matrix4x4 At(int joint, float? ahead) =>
        ahead is { } seconds ? _drawn.InModel(joint, pose.Version, seconds) : _tick.InModel(joint, pose.Version, 0f);

    /// <summary>A joint or a socket by its name, as <see cref="At"/> gives a joint, or null when the rig has neither.</summary>
    internal Matrix4x4? Named(string name, float? ahead)
    {
        int joint = skeleton.IndexOf(name);
        if (joint >= 0)
        {
            return At(joint, ahead);
        }

        return skeleton.SocketNamed(name) is { } socket ? socket.On(At(socket.Joint, ahead)) : null;
    }

    /// <summary>What a name could have been: "It has: " and the joints, then the sockets when there are any.</summary>
    internal static string Choices(Skeleton skeleton)
    {
        string joints = $"It has: {string.Join(", ", skeleton.Names)}.";
        return skeleton.Sockets.Length == 0 ? joints : $"{joints} Its sockets are: {string.Join(", ", skeleton.Sockets.Select(socket => socket.Name))}.";
    }

    /// <summary>Forgets every joint, for when the pose is laid out again.</summary>
    internal void Invalidate()
    {
        _tick.Invalidate();
        _drawn.Invalidate();
    }
}
