using System.Numerics;

namespace Super;

/// <summary>
/// Forces that depend on where each particle is now, so only a simulated emitter has them: Niagara's curl noise, point
/// attraction and vortex forces. They add to the speeds and forces in <see cref="ParticleMotion"/>. See docs/views.md.
/// </summary>
public static class ParticleForces
{
    /// <summary>
    /// Pushes particles through swirling air, about <paramref name="strength"/> metres per second, per second, with eddies
    /// about <paramref name="size"/> metres across. It's the curl of a noise field, so particles curl round each other
    /// without bunching up, which makes smoke and magic look alive.
    /// </summary>
    public static ParticleEmitter CurlNoise(this ParticleEmitter emitter, float strength, float size = 1f)
    {
        ParticleChecks.NeedsSimulated(emitter, nameof(CurlNoise));
        return emitter.Then(new CurlNoiseNode(ParticleChecks.FiniteValue(strength, nameof(strength)), ParticleChecks.Positive(size, nameof(size))));
    }

    /// <summary>
    /// Pulls particles towards a point in the emitter's space at <paramref name="strength"/> metres per second, per
    /// second, however far away they are. A negative strength pushes them away.
    /// </summary>
    public static ParticleEmitter Attract(this ParticleEmitter emitter, Vector3 point, float strength)
    {
        ParticleChecks.NeedsSimulated(emitter, nameof(Attract));
        return emitter.Then(new AttractNode(ParticleChecks.Finite(point, nameof(point)), ParticleChecks.FiniteValue(strength, nameof(strength))));
    }

    /// <summary>
    /// Turns particles round an axis through where the emitter is drawn, this many times a second, carrying their speed
    /// round with them, as in a whirlwind or a portal. The axis is up unless given. Negative turns the other way.
    /// </summary>
    public static ParticleEmitter Vortex(this ParticleEmitter emitter, float turnsPerSecond, Vector3? axis = null)
    {
        ParticleChecks.NeedsSimulated(emitter, nameof(Vortex));
        var around = axis ?? Vector3.UnitY;
        if (!(around.LengthSquared() > 1e-8f) || !float.IsFinite(around.LengthSquared()))
        {
            throw new ArgumentOutOfRangeException(nameof(axis), axis, "A vortex needs an axis to turn round.");
        }

        return emitter.Then(new VortexNode(ParticleChecks.FiniteValue(turnsPerSecond, nameof(turnsPerSecond)), Vector3.Normalize(around)));
    }
}
