using System.Numerics;

namespace Super;

/// <summary>Exact damped oscillator for a constant goal. Frequency in Hz, damping ratio from zero to one.</summary>
public readonly struct Spring
{
    private readonly float _xx, _xv, _vx, _vv;

    public Spring(float frequency, float damping, float seconds)
    {
        if (!(frequency > 0 && damping >= 0 && damping <= 1 && seconds >= 0) || !float.IsFinite(frequency + seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(frequency), "Use positive Hz, damping in [0,1] and nonnegative seconds.");
        }

        double omega = 2 * Math.PI * frequency;
        double drag = omega * damping;
        double wave = omega * Math.Sqrt(1 - (double)damping * damping);
        double decay = Math.Exp(-drag * seconds);
        double c = decay * Math.Cos(wave * seconds);
        double s = decay * (wave == 0 ? seconds : Math.Sin(wave * seconds) / wave);
        _xx = (float)(c + drag * s);
        _xv = (float)s;
        _vx = (float)(-omega * omega * s);
        _vv = (float)(c - drag * s);
    }

    public float Follow(float value, float goal, ref float velocity)
    {
        float offset = value - goal;
        float result = goal + _xx * offset + _xv * velocity;
        velocity = _vx * offset + _vv * velocity;
        return result;
    }

    public Vector3 Follow(Vector3 value, Vector3 goal, ref Vector3 velocity)
    {
        var offset = value - goal;
        var result = goal + _xx * offset + _xv * velocity;
        velocity = _vx * offset + _vv * velocity;
        return result;
    }

    public Quaternion Follow(Quaternion value, Quaternion goal, ref Vector3 angularVelocity)
    {
        var offset = Log(value * Quaternion.Inverse(goal));
        var result = Follow(offset, Vector3.Zero, ref angularVelocity);
        return Quaternion.Normalize(Exp(result) * goal);
    }

    internal static Vector3 Log(Quaternion rotation)
    {
        var v = new Vector3(rotation.X, rotation.Y, rotation.Z);
        float length = v.Length();
        float angle = 2 * MathF.Atan2(length, MathF.Abs(rotation.W));
        return length < 1e-8f ? Vector3.Zero : v * ((rotation.W < 0 ? -angle : angle) / length);
    }

    internal static Quaternion Exp(Vector3 vector)
    {
        float angle = vector.Length();
        return angle < 1e-8f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(vector / angle, angle);
    }
}
