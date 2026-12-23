using System.Numerics;

namespace Super;

/// <summary>How to bring a chain's tip to a target.</summary>
public enum ChainSolver
{
    Fabrik,
    Ccd,
}

/// <summary>A root and its successive children down to the tip. Limits are local turns from the incoming pose in radians.</summary>
public sealed class IkChain
{
    private readonly float[] _limits;
    internal readonly int[] Bones;
    internal readonly Rig Rig;

    public IkChain(Rig rig, string[] joints, float[]? limits = null)
    {
        if (joints.Length < 2 || limits is not null && limits.Length != joints.Length - 1)
        {
            throw new ArgumentException("Name at least two joints and give one limit per segment.");
        }

        Rig = rig;
        Bones = new int[joints.Length];
        _limits = new float[Bones.Length - 1];
        for (int i = 0; i < Bones.Length; i++)
        {
            int joint = rig.Skeleton.IndexOf(joints[i]);
            if (joint < 0 || i > 0 && rig.Skeleton.Parents[joint] != Bones[i - 1])
            {
                throw new ArgumentException($"Expected a connected chain at {joints[i]}.", nameof(joints));
            }

            Bones[i] = joint;
            if (i > 0)
            {
                _limits[i - 1] = CheckAngle(limits?[i - 1] ?? MathF.PI);
            }
        }
    }

    private static float CheckAngle(float angle) => angle >= 0 && angle <= MathF.PI
        ? angle : throw new ArgumentOutOfRangeException(nameof(angle));

    /// <summary>Set or replace a reach in model space. Zero weight removes it.</summary>
    public void Reach(AnimationPose pose, Vector3 target, ChainSolver solver = ChainSolver.Fabrik, float weight = 1)
    {
        if (pose.Rig != Rig || !float.IsFinite(target.LengthSquared()) || !Enum.IsDefined(solver) || !(weight >= 0 && weight <= 1))
        {
            throw new ArgumentException("Use this chain's rig, a finite target, a known solver and a weight from zero to one.");
        }

        pose.Joints.Ik.Chain(new ChainReach(this, target, solver, weight));
    }

    internal void Solve(SkeletonSpace space, Vector3 target, ChainSolver solver, float weight)
    {
        int n = Bones.Length;
        Span<Quaternion> initial = stackalloc Quaternion[n];
        Span<Vector3> points = stackalloc Vector3[n];
        Span<float> lengths = stackalloc float[n - 1];
        for (int i = 0; i < n; i++)
        {
            initial[i] = space.Pose[Bones[i]].Rotation;
            points[i] = space.Globals[Bones[i]].Translation;
            if (i > 0)
            {
                lengths[i - 1] = Vector3.Distance(points[i - 1], points[i]);
            }
        }

        SeedBend(space, points, target, initial[0]);
        for (int step = 0; step < 32 && Vector3.DistanceSquared(points[^1], target) > 1e-10f; step++)
        {
            if (solver == ChainSolver.Fabrik)
            {
                Fabrik(points, lengths, target);
            }

            Iterate(space, target, solver, initial, points);
            ReadPoints(space, points);
        }

        for (int i = 0; i < n - 1; i++)
        {
            ref var rotation = ref space.Pose[Bones[i]].Rotation;
            rotation = Quaternion.Normalize(Quaternion.Slerp(initial[i], rotation, weight));
        }

        space.Refresh(Bones[0]);
    }

    private void SeedBend(SkeletonSpace space, Span<Vector3> points, Vector3 target, Quaternion start)
    {
        // A straight chain has no preferred bend when the target lies inside it.
        var axis = points[^1] - points[0];
        var goal = target - points[0];
        if (points.Length > 2 && goal.LengthSquared() < axis.LengthSquared() &&
            Vector3.Cross(axis, goal).LengthSquared() < 1e-12f)
        {
            var side = MathF.Abs(axis.Y) < 0.9f * axis.Length() ? Vector3.UnitY : Vector3.UnitX;
            Aim(space, 0, Bones[^1], points[^1] + side * (0.1f * axis.Length()), start);
            ReadPoints(space, points);
        }
    }

    private void ReadPoints(SkeletonSpace space, Span<Vector3> points)
    {
        for (int i = 0; i < Bones.Length; i++)
        {
            points[i] = space.Globals[Bones[i]].Translation;
        }
    }

    private void Iterate(SkeletonSpace space, Vector3 target, ChainSolver solver, ReadOnlySpan<Quaternion> initial,
        ReadOnlySpan<Vector3> points)
    {
        for (int k = 0; k < Bones.Length - 1; k++)
        {
            int i = solver == ChainSolver.Fabrik ? k : Bones.Length - 2 - k;
            int end = solver == ChainSolver.Fabrik ? i + 1 : Bones.Length - 1;
            Aim(space, i, Bones[end], solver == ChainSolver.Fabrik ? points[end] : target, initial[i]);
        }
    }

    private void Aim(SkeletonSpace space, int index, int end, Vector3 goal, Quaternion start)
    {
        int joint = Bones[index];
        Vector3 pivot = space.Globals[joint].Translation;
        var from = space.Globals[end].Translation - pivot;
        var to = goal - pivot;
        if (from.LengthSquared() < 1e-12f || to.LengthSquared() < 1e-12f)
        {
            return;
        }

        space.Turn(joint, SkeletonSpace.Between(from, to));
        ref var rotation = ref space.Pose[joint].Rotation;
        float angle = 2 * MathF.Acos(Math.Min(1, MathF.Abs(Quaternion.Dot(start, rotation))));
        if (angle > _limits[index])
        {
            rotation = Quaternion.Normalize(Quaternion.Slerp(start, rotation, _limits[index] / angle));
        }

        space.Refresh(joint);
    }

    private static void Fabrik(Span<Vector3> points, ReadOnlySpan<float> lengths, Vector3 target)
    {
        var root = points[0];
        points[^1] = target;
        for (int i = points.Length - 2; i >= 0; i--)
        {
            points[i] = AtDistance(points[i + 1], points[i], lengths[i]);
        }

        points[0] = root;
        for (int i = 1; i < points.Length; i++)
        {
            points[i] = AtDistance(points[i - 1], points[i], lengths[i - 1]);
        }
    }

    private static Vector3 AtDistance(Vector3 origin, Vector3 point, float length)
    {
        var delta = point - origin;
        return origin + length * (delta.LengthSquared() > 1e-12f ? Vector3.Normalize(delta) : Vector3.UnitY);
    }
}

internal readonly record struct ChainReach(IkChain Chain, Vector3 Target, ChainSolver Solver, float Weight);
