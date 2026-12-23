using System.Numerics;
using Rendition;

namespace Super;

/// <summary>A vertical probe at a world point. Return false over a gap.</summary>
public interface IGroundQuery
{
    bool Probe(Vector3 at, out GroundContact contact);
}

/// <summary>World height and upward surface normal.</summary>
public readonly record struct GroundContact(float Height, Vector3 Normal);

/// <summary>A leg and the vertical distance from the tip joint to its sole in model units.</summary>
public readonly record struct Foot(Limb Leg, float SoleHeight);

/// <summary>One character's foot contacts. Update once per tick, never once per render pass.</summary>
public sealed class FootPlacement
{
    private readonly AnimationPose _pose;
    private readonly int _pelvis;
    private readonly Foot[] _feet;
    private readonly Contact[] _contacts;
    private Vector3 _drop;
    private float _weight;

    public FootPlacement(AnimationPose pose, string pelvis, params Foot[] feet)
    {
        _pose = pose;
        _pelvis = pose.Joints.Index(pelvis);
        _feet = [.. feet];
        _contacts = new Contact[feet.Length];
        foreach (var foot in feet)
        {
            if (foot.Leg.Rig != pose.Rig || !Limb.IsUnder(pose.Rig.Skeleton.Parents, foot.Leg.Upper, _pelvis) ||
                !float.IsFinite(foot.SoleHeight) || foot.SoleHeight < 0)
            {
                throw new ArgumentException("Each leg must descend from the pelvis and have a nonnegative sole height.");
            }
        }
    }

    /// <summary>Follow the ground under the animated feet. Zero smoothing snaps to the sample. Zero weight releases all feet.</summary>
    public void Update(IGroundQuery ground, Matrix4x4 model, float seconds, float smoothing = 0.08f, float weight = 1)
    {
        if (!(weight >= 0 && weight <= 1) || !(seconds >= 0 && smoothing >= 0) || !float.IsFinite(seconds + smoothing) ||
            !Matrix4x4.Invert(model, out var inverse) || !Matrix4x4.Decompose(model, out _, out var rotation, out _))
        {
            throw new ArgumentException("Use a nonsingular model, nonnegative times and a weight from zero to one.");
        }

        _pose.Joints.Ik.Plant(null);
        if (weight == 0)
        {
            Array.Clear(_contacts);
            return;
        }

        _weight = weight;
        float blend = smoothing == 0 ? 1 : 1 - MathF.Exp(-seconds / smoothing);
        int count = _pose.Rig.Skeleton.Count;
        Span<Matrix4x4> joints = stackalloc Matrix4x4[count];
        Sample(joints);
        ProbeFeet(ground, (model, inverse, Quaternion.Inverse(rotation)), joints, blend);
        _pose.Joints.Ik.Plant(this);
    }

    private void ProbeFeet(IGroundQuery ground, (Matrix4x4 Model, Matrix4x4 Inverse, Quaternion Rotation) frame,
        ReadOnlySpan<Matrix4x4> joints, float blend)
    {
        var (model, inverse, toModel) = frame;
        float drop = 0;
        for (int i = 0; i < _feet.Length; i++)
        {
            var foot = _feet[i];
            var tip = joints[foot.Leg.Tip].Translation;
            var sole = Vector3.Transform(tip - foot.SoleHeight * Vector3.UnitY, model);
            ref var contact = ref _contacts[i];
            if (!ground.Probe(sole, out var hit))
            {
                contact = default;
                continue;
            }

            contact.Follow(hit, sole.Y, blend);
            drop = Math.Min(drop, contact.Offset);
            contact.Goal = tip + Vector3.TransformNormal(Vector3.UnitY * contact.Offset, inverse);
            contact.Up = Vector3.Transform(contact.Normal, toModel);
        }

        _drop = Vector3.TransformNormal(Vector3.UnitY * (drop * _weight), inverse);
    }

    private void Sample(Span<Matrix4x4> joints)
    {
        var skeleton = _pose.Rig.Skeleton;
        Span<JointPose> locals = stackalloc JointPose[joints.Length];
        _pose.Evaluate(0, locals, stackalloc JointPose[joints.Length]);
        for (int i = 0; i < joints.Length; i++)
        {
            int parent = skeleton.Parents[i];
            joints[i] = locals[i].Matrix * (parent < 0 ? skeleton.RootTransform : joints[parent]);
        }
    }

    internal void Solve(SkeletonSpace space, Matrix4x4 inverse, Quaternion root)
    {
        int parent = space.Parents[_pelvis];
        var shift = Vector3.TransformNormal(_drop, inverse);
        if (parent >= 0 && Matrix4x4.Invert(space.Globals[parent], out var local))
        {
            shift = Vector3.TransformNormal(shift, local);
        }

        space.Pose[_pelvis].Position += shift;
        space.Refresh(_pelvis);
        for (int i = 0; i < _feet.Length; i++)
        {
            ref readonly var contact = ref _contacts[i];
            if (!contact.Valid)
            {
                continue;
            }

            var leg = _feet[i].Leg;
            var tilt = SkeletonSpace.Within(SkeletonSpace.Between(Vector3.UnitY, contact.Up), root);
            var options = new ReachOptions(EndRotation: tilt * space.Turned[leg.End]);
            space.Reach(leg.Joints, default, _weight, Vector3.Transform(contact.Goal, inverse), options);
        }
    }

    private struct Contact
    {
        public bool Valid;
        public float Offset;
        public Vector3 Normal;
        public Vector3 Goal;
        public Vector3 Up;

        public void Follow(GroundContact hit, float height, float blend)
        {
            if (!float.IsFinite(hit.Height) || !float.IsFinite(hit.Normal.LengthSquared()) || !(hit.Normal.Y > 0))
            {
                throw new ArgumentException("Ground needs a finite height and an upward normal.");
            }

            float amount = Valid ? blend : 1;
            Offset = float.Lerp(Offset, hit.Height - height, amount);
            Normal = Vector3.Normalize(Vector3.Lerp(Normal, Vector3.Normalize(hit.Normal), amount));
            Valid = true;
        }
    }
}
