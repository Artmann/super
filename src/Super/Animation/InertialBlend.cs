using System.Numerics;
using Rendition;

namespace Super;

/// <summary>Decay the outgoing pose and velocity difference over the incoming clip.</summary>
internal sealed class InertialBlend(int count) : IPoseModifier
{
    private readonly JointPose[] _last = new JointPose[count];
    private readonly JointPose[] _start = new JointPose[count];
    private readonly Delta[] _velocity = new Delta[count];
    private readonly Delta[] _offset = new Delta[count];
    private readonly Delta[] _rate = new Delta[count];
    private float _duration, _elapsed;
    private bool _pending;

    internal void Begin(AnimationPose pose, float duration)
    {
        pose.Sample(0, _start, stackalloc JointPose[count]);
        _duration = duration;
        _elapsed = 0;
        _pending = duration > 0;
    }

    internal void Capture(AnimationPose pose)
    {
        pose.Sample(0, _last, stackalloc JointPose[count]);
    }

    public void Apply(ref PoseContext pose, GameTime time)
    {
        float dt = time.DeltaSeconds;
        if (dt == 0)
        {
            for (int i = 0; i < count; i++)
            {
                pose.SetLocal(i, _last[i]);
            }

            return;
        }

        _elapsed += dt;
        float t = _elapsed < _duration ? _elapsed / _duration : 1;
        float fade = (1 - t) * (1 - t);
        for (int i = 0; i < count; i++)
        {
            var local = pose.Local(i);
            if (_pending)
            {
                _offset[i] = Difference(_last[i], _start[i]);
                _rate[i] = _velocity[i] - Difference(local, _start[i]) * (1 / dt);
            }

            if (t < 1)
            {
                var delta = _offset[i] * ((1 + 2 * t) * fade) + _rate[i] * (_elapsed * fade);
                local.Position += delta.Position;
                local.Scale += delta.Scale;
                local.Rotation = Quaternion.Normalize(Spring.Exp(delta.Rotation) * local.Rotation);
                pose.SetLocal(i, local);
            }

            _velocity[i] = Difference(local, _last[i]) * (1 / dt);
            _last[i] = local;
        }

        _pending = false;
    }

    private static Delta Difference(JointPose a, JointPose b) =>
        new(a.Position - b.Position, Spring.Log(a.Rotation * Quaternion.Inverse(b.Rotation)), a.Scale - b.Scale);

    private readonly record struct Delta(Vector3 Position, Vector3 Rotation, Vector3 Scale)
    {
        public static Delta operator *(Delta a, float b) => new(a.Position * b, a.Rotation * b, a.Scale * b);
        public static Delta operator +(Delta a, Delta b) => new(a.Position + b.Position, a.Rotation + b.Rotation, a.Scale + b.Scale);
        public static Delta operator -(Delta a, Delta b) => a + b * -1;
    }
}
