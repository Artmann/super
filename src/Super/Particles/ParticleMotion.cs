using System.Numerics;

namespace Super;

/// <summary>
/// The nodes for how an emitter's particles move: the speeds they start with and the forces
/// on them, which add up, then motions on top of the flight, which apply in the order they
/// were added.
/// </summary>
public static class ParticleMotion
{
    /// <summary>A speed every particle starts with, in metres per second. Spread makes each a little faster or slower, as a fraction: 0.2 gives 80% to 120%.</summary>
    public static ParticleEmitter Velocity(this ParticleEmitter emitter, Vector3 velocity, float spread = 0f) =>
        emitter.Then(new VelocityNode(ParticleChecks.Finite(velocity, nameof(velocity)), ParticleChecks.Fraction(spread, nameof(spread), 1f)));

    /// <summary>Flings particles out from the middle of the shape at about this many metres per second, from half to one and a half times it.</summary>
    public static ParticleEmitter Outward(this ParticleEmitter emitter, float speed) =>
        emitter.Then(new OutwardNode(ParticleChecks.NotNegative(speed, nameof(speed))));

    /// <summary>Adds up to this many metres per second in a random direction.</summary>
    public static ParticleEmitter Scatter(this ParticleEmitter emitter, float speed) =>
        emitter.Then(new ScatterNode(ParticleChecks.NotNegative(speed, nameof(speed))));

    /// <summary>Shoots particles within a cone round a direction, this many radians either side of it, at about this speed.</summary>
    public static ParticleEmitter Cone(this ParticleEmitter emitter, Vector3 direction, float angle, float speed)
    {
        if (!(direction.LengthSquared() > 1e-8f) || !float.IsFinite(direction.LengthSquared()))
        {
            throw new ArgumentOutOfRangeException(nameof(direction), direction, "A cone needs a direction to point in.");
        }

        if (!(angle >= 0f && angle <= MathF.PI))
        {
            throw new ArgumentOutOfRangeException(nameof(angle), angle, "A cone's angle must be from 0 to pi radians.");
        }

        return emitter.Then(new ConeNode(Vector3.Normalize(direction), angle, ParticleChecks.NotNegative(speed, nameof(speed))));
    }

    /// <summary>
    /// Slows particles down, per second. At 2, a particle has lost about 86% of its speed
    /// after one second. It also caps how fast gravity can move them.
    /// </summary>
    public static ParticleEmitter Drag(this ParticleEmitter emitter, float perSecond) =>
        emitter.Then(new DragNode(ParticleChecks.NotNegative(perSecond, nameof(perSecond))));

    /// <summary>
    /// A pull in metres per second, per second, in the world. A positive y rises, as warm air does.
    /// Spread makes each particle's pull a little stronger or weaker, as a fraction: 0.2 gives 80% to 120%.
    /// </summary>
    public static ParticleEmitter Gravity(this ParticleEmitter emitter, Vector3 pull, float spread = 0f) =>
        emitter.Then(new GravityNode(ParticleChecks.Finite(pull, nameof(pull)), ParticleChecks.Fraction(spread, nameof(spread), 1f)));

    /// <summary>A pull straight down, in metres per second, per second: 9.8 falls as things do on Earth, and a negative one rises.</summary>
    public static ParticleEmitter Gravity(this ParticleEmitter emitter, float down, float spread = 0f) =>
        emitter.Gravity(new Vector3(0f, -down, 0f), spread);

    /// <summary>
    /// A level floor that falling particles bounce off, this many metres above where the emitter is drawn
    /// (below, when negative). In an effect that is where the effect is drawn, whatever the emitter's offset in it.
    /// A particle born under the floor starts on it. A particle that lands keeps <paramref name="bounce"/> of its speed upwards and
    /// loses <paramref name="friction"/> of its speed along the floor, both from 0 to 1, and once it
    /// has no bounce left it slides to a stop, slowed by the friction times the pull down. The floor is flat and is all a particle can hit: it isn't the scene.
    /// </summary>
    public static ParticleEmitter Bounce(this ParticleEmitter emitter, float floor = 0f, float bounce = 0.5f, float friction = 0.25f) =>
        emitter.Then(new FloorNode(
            ParticleChecks.FiniteValue(floor, nameof(floor)),
            ParticleChecks.Fraction(bounce, nameof(bounce), 1f),
            ParticleChecks.Fraction(friction, nameof(friction), 1f)));

    /// <summary>Air moving this fast in the world. It needs <see cref="Drag"/> to catch particles; the more drag, the sooner they move with it.</summary>
    public static ParticleEmitter Wind(this ParticleEmitter emitter, Vector3 velocity) =>
        emitter.Then(new WindNode(ParticleChecks.Finite(velocity, nameof(velocity))));

    /// <summary>A smooth, wandering sway of up to about this many metres, changing about this many times a second.</summary>
    public static ParticleEmitter Wobble(this ParticleEmitter emitter, float metres, float perSecond = 1f) =>
        emitter.Wobble(new Vector3(ParticleChecks.NotNegative(metres, nameof(metres))), perSecond);

    /// <summary>
    /// A smooth, wandering sway of up to about this many metres on each axis of the world, changing about this many times
    /// a second. A zero keeps particles still on that axis, such as a drift across water that never rises off it.
    /// </summary>
    public static ParticleEmitter Wobble(this ParticleEmitter emitter, Vector3 metres, float perSecond = 1f)
    {
        if (!(metres.X >= 0f && metres.Y >= 0f && metres.Z >= 0f) || !float.IsFinite(metres.X + metres.Y + metres.Z))
        {
            throw new ArgumentOutOfRangeException(nameof(metres), metres, "A wobble can't be negative on any axis.");
        }

        return emitter.Then(new WobbleNode(metres, ParticleChecks.NotNegative(perSecond, nameof(perSecond))));
    }

    /// <summary>Turns particles round the effect's upright axis through its middle, this many times a second. Negative turns the other way.</summary>
    public static ParticleEmitter Swirl(this ParticleEmitter emitter, float turnsPerSecond) =>
        emitter.Then(new SwirlNode(ParticleChecks.FiniteValue(turnsPerSecond, nameof(turnsPerSecond))));
}
