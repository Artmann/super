using System.Numerics;
using Rendition;

namespace Super.Cook.Models;

/// <summary>A humanoid skeleton to retarget clips from or to: its joints, parents first, their rest poses and its bones.</summary>
internal sealed class RetargetSkeleton
{
    public RetargetSkeleton(int[] parents, JointPose[] rest, HumanoidBones bones)
    {
        if (bones.Missing.Count > 0)
        {
            throw new ArgumentException($"The skeleton isn't a humanoid; it has no {string.Join(", ", bones.Missing)}.", nameof(bones));
        }

        Parents = parents;
        Rest = rest;
        Bones = bones;
        RestGlobal = new Matrix4x4[parents.Length];
        RestTurn = new Quaternion[parents.Length];
        for (int joint = 0; joint < parents.Length; joint++)
        {
            int parent = parents[joint];
            RestGlobal[joint] = parent >= 0 ? rest[joint].Matrix * RestGlobal[parent] : rest[joint].Matrix;
            RestTurn[joint] = parent >= 0 ? Turn(rest[joint].Rotation, RestTurn[parent]) : Quaternion.Normalize(rest[joint].Rotation);
        }

        Up = NearestAxis(At(HumanBone.Head) - At(HumanBone.Hips));
        var side = At(HumanBone.LeftUpperLeg) - At(HumanBone.RightUpperLeg);
        var left = Vector3.Normalize(side - Up * Vector3.Dot(side, Up));
        var forward = Vector3.Cross(left, Up);
        Facing = Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            left.X, left.Y, left.Z, 0f,
            Up.X, Up.Y, Up.Z, 0f,
            forward.X, forward.Y, forward.Z, 0f,
            0f, 0f, 0f, 1f));
        var feet = (At(HumanBone.LeftFoot) + At(HumanBone.RightFoot)) / 2f;
        HipHeight = Vector3.Dot(At(HumanBone.Hips) - feet, Up);
    }

    public int[] Parents { get; }

    public JointPose[] Rest { get; }

    public HumanoidBones Bones { get; }

    /// <summary>Each joint's rest transform in the skeleton's whole space.</summary>
    public Matrix4x4[] RestGlobal { get; }

    /// <summary>Each joint's rest rotation in the skeleton's whole space.</summary>
    public Quaternion[] RestTurn { get; }

    /// <summary>
    /// The way up: the axis nearest the way from the hips to the head at rest. A body that leans a little at rest still
    /// stands on level ground, so what it walks along must not lean with it.
    /// </summary>
    public Vector3 Up { get; }

    /// <summary>
    /// Turns x to the body's left, y to its up and z to its front, as it stands at rest, so two skeletons that face
    /// different ways, or stand on different axes, can be lined up.
    /// </summary>
    public Quaternion Facing { get; }

    /// <summary>How far the hips are above the ankles at rest, in the skeleton's units.</summary>
    public float HipHeight { get; }

    /// <summary>Where the bone is at rest.</summary>
    public Vector3 At(HumanBone bone) => RestGlobal[Bones[bone]].Translation;

    private static Vector3 NearestAxis(Vector3 way)
    {
        var size = Vector3.Abs(way);
        return size.Y >= size.X && size.Y >= size.Z ? new Vector3(0f, MathF.Sign(way.Y), 0f)
            : size.Z >= size.X ? new Vector3(0f, 0f, MathF.Sign(way.Z))
            : new Vector3(MathF.Sign(way.X), 0f, 0f);
    }

    /// <summary>A rotation, then its parent's, as one rotation.</summary>
    public static Quaternion Turn(Quaternion local, Quaternion parent) => Quaternion.Normalize(Quaternion.Concatenate(local, parent));
}

/// <summary>
/// Plays a clip made for one humanoid skeleton on another, whose joints have other names, other rest poses and other
/// lengths. Each bone of the body turns in the target as far from its rest as the source's turns from its own, measured
/// in the whole skeleton, so a spine of another length or a joint between bones doesn't throw it off. A bone that rests
/// another way, such as an arm in an A-pose against one in a T-pose, is first turned to lie as the source's does.
/// Only the hips move, as far as the source's do times how much taller the target's hips are; every other joint
/// keeps the target's own lengths. Joints that aren't human bones keep their rest pose. With its feet planted, each leg
/// then bends so a foot on the ground goes as far from its rest as the source's does, scaled as the hips' travel is.
/// </summary>
internal sealed class ClipRetarget
{
    private readonly RetargetSkeleton _from;
    private readonly RetargetSkeleton _to;
    private readonly Quaternion _facing;
    private readonly float _scale;
    private readonly int[] _sourceOf;
    private readonly Quaternion[] _align;
    private readonly int _hips;
    private readonly Matrix4x4 _aboveHips;
    private readonly bool _plantFeet;

    // The heights of an ankle over its rest, as shares of the hips' height, that a foot is planted below, and is free
    // above. A walk's ankle rises about a tenth before its toes leave the ground.
    private const float Planted = 0.1f;
    private const float Free = 0.3f;

    public ClipRetarget(RetargetSkeleton from, RetargetSkeleton to, bool plantFeet = false)
    {
        _plantFeet = plantFeet && from.HipHeight > 0f;
        _from = from;
        _to = to;
        _facing = Quaternion.Normalize(Quaternion.Concatenate(Quaternion.Inverse(from.Facing), to.Facing));
        _scale = from.HipHeight > 0f && to.HipHeight > 0f ? to.HipHeight / from.HipHeight : 1f;
        _sourceOf = new int[to.Parents.Length];
        _align = new Quaternion[to.Parents.Length];
        Array.Fill(_sourceOf, -1);
        Array.Fill(_align, Quaternion.Identity);
        foreach (var (bone, joint) in to.Bones.Found)
        {
            if (from.Bones[bone] >= 0)
            {
                _sourceOf[joint] = from.Bones[bone];
                _align[joint] = Align(bone);
            }
        }

        _hips = to.Bones[HumanBone.Hips];
        int parent = to.Parents[_hips];
        _aboveHips = parent >= 0 && Matrix4x4.Invert(to.RestGlobal[parent], out var inverse) ? inverse : Matrix4x4.Identity;
    }

    /// <summary>The target's frames for the source's, which hold every source joint's local pose, frame after frame.</summary>
    public JointPose[] Frames(JointPose[] source)
    {
        int sourceCount = _from.Parents.Length;
        int targetCount = _to.Parents.Length;
        int frameCount = source.Length / sourceCount;
        var frames = new JointPose[frameCount * targetCount];
        var global = new Matrix4x4[sourceCount];
        var sourceTurn = new Quaternion[sourceCount];
        var targetTurn = new Quaternion[targetCount];
        for (int frame = 0; frame < frameCount; frame++)
        {
            var locals = source.AsSpan(frame * sourceCount, sourceCount);
            for (int joint = 0; joint < sourceCount; joint++)
            {
                int parent = _from.Parents[joint];
                global[joint] = parent >= 0 ? locals[joint].Matrix * global[parent] : locals[joint].Matrix;
                sourceTurn[joint] = parent >= 0 ? RetargetSkeleton.Turn(locals[joint].Rotation, sourceTurn[parent]) : Quaternion.Normalize(locals[joint].Rotation);
            }

            var into = frames.AsSpan(frame * targetCount, targetCount);
            for (int joint = 0; joint < targetCount; joint++)
            {
                into[joint] = Pose(joint, sourceTurn, targetTurn);
            }

            into[_hips].Position = Vector3.Transform(Follow(HumanBone.Hips, global), _aboveHips);
            if (_plantFeet)
            {
                PlantFeet(into, global);
            }
        }

        return frames;
    }

    /// <summary>Bends the legs of a retargeted frame so its feet stand where the source's do, as far as they're on the ground.</summary>
    private void PlantFeet(Span<JointPose> pose, Matrix4x4[] source)
    {
        var space = new SkeletonSpace(_to.Parents, pose, new Matrix4x4[pose.Length], new Quaternion[pose.Length]);
        for (int joint = 0; joint < pose.Length; joint++)
        {
            space.Place(joint);
        }

        PlantFoot(space, source, HumanBone.LeftUpperLeg, HumanBone.LeftLowerLeg, HumanBone.LeftFoot);
        PlantFoot(space, source, HumanBone.RightUpperLeg, HumanBone.RightLowerLeg, HumanBone.RightFoot);
    }

    private void PlantFoot(in SkeletonSpace space, Matrix4x4[] source, HumanBone upper, HumanBone lower, HumanBone foot)
    {
        var ankle = source[_from.Bones[foot]].Translation;
        float lifted = Vector3.Dot(ankle - _from.At(foot), _from.Up) / _from.HipHeight;
        float free = Math.Clamp((lifted - Planted) / (Free - Planted), 0f, 1f);
        int end = _to.Bones[foot];
        var leg = new LimbJoints(_to.Bones[upper], _to.Bones[lower], end, end);
        space.Reach(leg, Vector3.Zero, 1f - free * free * (3f - 2f * free), Follow(foot, source));
    }

    /// <summary>A target joint's local pose, given every source joint's turn and the target's turns of its parents.</summary>
    private JointPose Pose(int joint, Quaternion[] sourceTurn, Quaternion[] targetTurn)
    {
        var rest = _to.Rest[joint];
        int parent = _to.Parents[joint];
        var parentTurn = parent >= 0 ? targetTurn[parent] : Quaternion.Identity;
        int source = _sourceOf[joint];
        if (source < 0)
        {
            targetTurn[joint] = RetargetSkeleton.Turn(rest.Rotation, parentTurn);
            return rest;
        }

        // How far the source bone has turned from its rest, in the source's space, then the same turn in the target's.
        var turned = Quaternion.Concatenate(Quaternion.Inverse(_from.RestTurn[source]), sourceTurn[source]);
        var moved = Quaternion.Concatenate(Quaternion.Concatenate(Quaternion.Inverse(_facing), turned), _facing);
        var turn = RetargetSkeleton.Turn(Quaternion.Concatenate(_to.RestTurn[joint], _align[joint]), moved);
        targetTurn[joint] = turn;
        return new JointPose(rest.Position, Quaternion.Normalize(Quaternion.Concatenate(turn, Quaternion.Inverse(parentTurn))), rest.Scale);
    }

    /// <summary>
    /// Where a bone goes in the target's whole space to follow the source's: as far from its own rest, scaled by how
    /// much taller the target's hips are.
    /// </summary>
    private Vector3 Follow(HumanBone bone, Matrix4x4[] source) =>
        _to.At(bone) + Vector3.Transform(source[_from.Bones[bone]].Translation - _from.At(bone), _facing) * _scale;

    /// <summary>
    /// The turn that lays the target's bone at rest along the source's: from its own joint towards the next bone
    /// along, such as the forearm from the upper arm. None for a bone with no next bone in both skeletons.
    /// </summary>
    private Quaternion Align(HumanBone bone)
    {
        foreach (var next in Next(bone))
        {
            if (_from.Bones[next] < 0 || _to.Bones[next] < 0)
            {
                continue;
            }

            var target = _to.At(next) - _to.At(bone);
            var source = Vector3.Transform(_from.At(next) - _from.At(bone), _facing);
            return target.LengthSquared() > 0f && source.LengthSquared() > 0f
                ? FromTo(Vector3.Normalize(target), Vector3.Normalize(source))
                : Quaternion.Identity;
        }

        return Quaternion.Identity;
    }

    // The bones each left or middle bone points towards, nearest first. Fingers point to their next segment.
    private static readonly Dictionary<HumanBone, HumanBone[]> Towards = new()
    {
        [HumanBone.Spine] = [HumanBone.Chest, HumanBone.UpperChest, HumanBone.Neck, HumanBone.Head],
        [HumanBone.Chest] = [HumanBone.UpperChest, HumanBone.Neck, HumanBone.Head],
        [HumanBone.UpperChest] = [HumanBone.Neck, HumanBone.Head],
        [HumanBone.Neck] = [HumanBone.Head],
        [HumanBone.LeftShoulder] = [HumanBone.LeftUpperArm],
        [HumanBone.LeftUpperArm] = [HumanBone.LeftLowerArm],
        [HumanBone.LeftLowerArm] = [HumanBone.LeftHand],
        [HumanBone.LeftHand] = [HumanBone.LeftMiddle1],
        [HumanBone.LeftUpperLeg] = [HumanBone.LeftLowerLeg],
        [HumanBone.LeftLowerLeg] = [HumanBone.LeftFoot],
        [HumanBone.LeftFoot] = [HumanBone.LeftToes],
    };

    /// <summary>The bones a bone points towards, nearest first. The hips and the head have none.</summary>
    private static HumanBone[] Next(HumanBone bone)
    {
        var mirrored = bone.Mirror();
        bool right = bone > mirrored;
        var left = right ? mirrored : bone;
        bool finger = left is >= HumanBone.LeftThumb1 and <= HumanBone.LeftLittle3 && (left - HumanBone.LeftThumb1) % 3 < 2;
        HumanBone[] next = Towards.TryGetValue(left, out var found) ? found : finger ? [left + 1] : [];
        return right ? next.Select(HumanBoneSides.Mirror).ToArray() : next;
    }

    /// <summary>The shortest turn from one direction to another.</summary>
    private static Quaternion FromTo(Vector3 from, Vector3 to)
    {
        float dot = Vector3.Dot(from, to);
        if (dot < -0.99999f)
        {
            var axis = Vector3.Cross(Vector3.UnitX, from);
            axis = axis.LengthSquared() > 1e-6f ? axis : Vector3.Cross(Vector3.UnitY, from);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
        }

        var cross = Vector3.Cross(from, to);
        return Quaternion.Normalize(new Quaternion(cross, 1f + dot));
    }
}
