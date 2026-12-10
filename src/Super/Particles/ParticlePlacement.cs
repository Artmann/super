using System.Numerics;

namespace Super;

/// <summary>
/// Where an emitter is drawn: the transform to the world, its offset in the effect, and how
/// much a line drawn from and to stretches the offset's and the shapes' x.
/// </summary>
internal readonly struct ParticlePlacement
{
    public ParticlePlacement(in Matrix4x4 toWorld, Vector3 offset, float stretch)
    {
        ToWorld = toWorld;
        EffectOffset = offset;
        LineStretch = stretch;
        MotionCentre = new ParticleFrame(
            Vector3.Transform(new Vector3(offset.X * stretch, offset.Y, offset.Z), toWorld),
            SafeNormalize(Vector3.TransformNormal(Vector3.UnitY, toWorld)));
        Facing = Turn(toWorld, MotionCentre.Up);
    }

    public Matrix4x4 ToWorld { get; }

    public Vector3 EffectOffset { get; }

    public float LineStretch { get; }

    /// <summary>The emitter's middle and upright axis in the world, for the motions that move round them.</summary>
    public ParticleFrame MotionCentre { get; }

    /// <summary>How the transform turns the emitter, without its size: what tilts a sprite that lies flat.</summary>
    public Quaternion Facing { get; }

    /// <summary>A start from the shape, moved by the offset, with its x stretched.</summary>
    public Vector3 Stretched(Vector3 start)
    {
        var local = start + EffectOffset;
        local.X = (start.X + EffectOffset.X) * LineStretch;
        return local;
    }

    // The turn that takes x and y to where the transform takes them, squared up when it skews.
    private static Quaternion Turn(in Matrix4x4 toWorld, Vector3 up)
    {
        var forward = Vector3.Cross(Vector3.TransformNormal(Vector3.UnitX, toWorld), up);
        if (forward.LengthSquared() < 1e-12f)
        {
            return Quaternion.Identity;
        }

        forward = Vector3.Normalize(forward);
        var right = Vector3.Cross(up, forward);
        return Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            right.X, right.Y, right.Z, 0f,
            up.X, up.Y, up.Z, 0f,
            forward.X, forward.Y, forward.Z, 0f,
            0f, 0f, 0f, 1f));
    }

    private static Vector3 SafeNormalize(Vector3 value) =>
        value.LengthSquared() > 1e-12f ? Vector3.Normalize(value) : Vector3.UnitY;
}
