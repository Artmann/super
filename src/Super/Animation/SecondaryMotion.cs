using System.Numerics;
using Rendition;

namespace Super;

/// <summary>Lag a joint's world orientation behind its animated target.</summary>
public sealed class SpringBone(int joint, float frequency = 3, float damping = 0.65f) : IPoseModifier
{
    private Quaternion? _rotation;
    private Vector3 _velocity;
    private Vector3 _position;
    private Quaternion _goal;

    public void Draw(DebugDraw draw, float size = 0.15f)
    {
        if (_rotation is { } rotation)
        {
            var axis = size * Vector3.UnitZ;
            draw.Line(_position, _position + Vector3.Transform(axis, _goal), Color.White, SkeletonDebug.Look);
            draw.Line(_position, _position + Vector3.Transform(axis, rotation), Color.Green, SkeletonDebug.Look);
        }
    }

    public void Reset()
    {
        _rotation = null;
        _velocity = default;
    }

    public void Apply(ref PoseContext pose, GameTime time)
    {
        var world = pose.Model(joint) * pose.World;
        if (!Matrix4x4.Decompose(world, out var scale, out var goal, out var position) ||
            !Matrix4x4.Invert(pose.World, out var inverse))
        {
            throw new InvalidOperationException("Spring bones need an invertible, shear-free world transform.");
        }

        var spring = new Spring(frequency, damping, time.DeltaSeconds);
        var rotation = spring.Follow(_rotation ?? goal, goal, ref _velocity);
        _rotation = rotation;
        _position = position;
        _goal = goal;
        var result = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);
        pose.SetModel(joint, result * inverse);
    }
}

/// <summary>World-space capsule. Equal endpoints describe a sphere.</summary>
public readonly record struct BodyCapsule(Vector3 Start, Vector3 End, float Radius)
{
    internal Vector3 Outside(Vector3 point)
    {
        var segment = End - Start;
        float length = segment.LengthSquared();
        float t = length == 0 ? 0 : Math.Clamp(Vector3.Dot(point - Start, segment) / length, 0, 1);
        var centre = Start + segment * t;
        var delta = point - centre;
        if (delta.LengthSquared() >= Radius * Radius)
        {
            return point;
        }

        return centre + Radius * (delta == Vector3.Zero ? Vector3.UnitX : Vector3.Normalize(delta));
    }
}

/// <summary>Verlet particles tethered to successive animated joints, including a terminal tip.</summary>
public sealed class DynamicChain : IPoseModifier
{
    private readonly int[] _bones;
    private readonly Vector3[] _previous, _points, _targets;
    private bool _ready;

    public DynamicChain(Skeleton skeleton, params int[] joints)
    {
        if (joints.Length < 2 || (uint)joints[0] >= skeleton.Count)
        {
            throw new ArgumentException("Supply a root and at least one child.");
        }

        for (int i = 1; i < joints.Length; i++)
        {
            if ((uint)joints[i] >= skeleton.Count || skeleton.Parents[joints[i]] != joints[i - 1])
            {
                throw new ArgumentException("Each joint must be a child of the previous one.");
            }
        }

        _bones = [.. joints];
        _previous = new Vector3[joints.Length];
        _points = new Vector3[joints.Length];
        _targets = new Vector3[joints.Length];
    }

    public Vector3 Gravity { get; set; } = new(0, -9.81f, 0);
    public float Stiffness { get; set; } = 100;
    public float Damping { get; set; } = 8;
    public BodyCapsule[] Colliders { get; set; } = [];
    public ReadOnlySpan<Vector3> Points => _points;
    public void Reset() => _ready = false;

    public void Apply(ref PoseContext pose, GameTime time)
    {
        for (int i = 0; i < _bones.Length; i++)
        {
            _targets[i] = Vector3.Transform(pose.Model(_bones[i]).Translation, pose.World);
        }

        if (!_ready)
        {
            _targets.CopyTo(_points, 0);
            _targets.CopyTo(_previous, 0);
            _ready = true;
        }

        float dt = Math.Min(0.1f, time.DeltaSeconds);
        int steps = (int)MathF.Ceiling(dt * 120);
        for (int step = 0; step < steps; step++)
        {
            Advance(dt / steps);
        }

        if (!Matrix4x4.Invert(pose.World, out var inverse))
        {
            throw new InvalidOperationException("A chain needs an invertible world transform.");
        }

        for (int i = 1; i < _bones.Length; i++)
        {
            int parent = _bones[i - 1];
            var model = pose.Model(parent);
            var from = pose.Model(_bones[i]).Translation - model.Translation;
            var to = Vector3.Transform(_points[i], inverse) - model.Translation;
            if (from.LengthSquared() > 1e-12f && to.LengthSquared() > 1e-12f)
            {
                var turn = Matrix4x4.CreateFromQuaternion(SkeletonSpace.Between(from, to));
                pose.SetModel(parent, (model * turn) with { Translation = model.Translation });
            }
        }
    }

    private void Advance(float dt)
    {
        _points[0] = _targets[0];
        float retention = MathF.Exp(-Damping * dt);
        for (int i = 1; i < _bones.Length; i++)
        {
            var current = _points[i];
            var force = Gravity + Stiffness * (_targets[i] - current);
            var next = current + retention * (current - _previous[i]) + force * (dt * dt);
            _previous[i] = current;
            var rest = _targets[i] - _targets[i - 1];
            for (int pass = 0; pass < 4; pass++)
            {
                foreach (var collider in Colliders)
                {
                    next = collider.Outside(next);
                }

                var delta = next - _points[i - 1];
                next = _points[i - 1] + (delta.LengthSquared() < 1e-12f ? rest : Vector3.Normalize(delta) * rest.Length());
            }

            _points[i] = next;
        }
    }

    public void Draw(DebugDraw draw)
    {
        for (int i = 1; i < _points.Length; i++)
        {
            draw.Line(_points[i - 1], _points[i], Color.Green, SkeletonDebug.Look);
        }
    }
}
