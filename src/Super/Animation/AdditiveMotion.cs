using System.Numerics;

namespace Super;

/// <summary>Local breathing, deterministic noise, turn lean and decaying recoil on a joint.</summary>
public sealed class AdditiveMotion(int joint, int seed = 0) : IPoseModifier
{
    private float _phase;
    private Vector3 _kick;
    public float BreathsPerSecond { get; set; } = 0.3f;
    public Vector3 Breath { get; set; }
    public Vector3 Noise { get; set; }
    public float Lean { get; set; }

    public void Recoil(Vector3 radians) => _kick += radians;

    public void Apply(ref PoseContext pose, GameTime time)
    {
        _phase += time.DeltaSeconds;
        var local = pose.Local(joint);
        local.Position += Breath * MathF.Sin(MathF.Tau * BreathsPerSecond * _phase);
        var noise = new Vector3(MathF.Sin(7 * _phase + seed), MathF.Sin(11.3f * _phase + seed), MathF.Cos(5.7f * _phase + seed));
        var angles = _kick + Noise * noise + Vector3.UnitZ * Lean;
        local.Rotation = Quaternion.Normalize(local.Rotation * Spring.Exp(angles));
        pose.SetLocal(joint, local);
        _kick *= MathF.Exp(-12 * time.DeltaSeconds);
    }
}
