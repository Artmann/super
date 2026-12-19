using Rendition;

namespace Super;

/// <summary>What a simulated particle does when it runs into the scene.</summary>
public enum ParticleHit
{
    /// <summary>Bounces off, keeping some of its speed.</summary>
    Bounce,

    /// <summary>Stays where it hit for the rest of its life, like paint or snow.</summary>
    Stick,

    /// <summary>Dies there, like a raindrop.</summary>
    Die,
}

/// <summary>
/// The nodes that let simulated particles run into the scene and start other emitters where they hit or die, the way
/// Niagara's collision module and events work. See docs/views.md.
/// </summary>
public static class ParticleCollision
{
    /// <summary>The most particles one event can start.</summary>
    public const int MostPerEvent = 1024;

    /// <summary>
    /// Lets particles run into whatever is on screen, using the depth and normals the scene drew this frame, as Niagara's
    /// and Unity's GPU particles do. A particle keeps <paramref name="bounce"/> of its speed off the surface and loses
    /// <paramref name="friction"/> of its speed along it, both from 0 to 1. It can't hit what's off screen or hidden behind
    /// something nearer the camera, so a particle there flies on.
    /// </summary>
    public static ParticleEmitter Collide(this ParticleEmitter emitter, float bounce = 0.3f, float friction = 0.2f, ParticleHit onHit = ParticleHit.Bounce)
    {
        ParticleChecks.NeedsSimulated(emitter, nameof(Collide));
        if (!Enum.IsDefined(onHit))
        {
            throw new ArgumentOutOfRangeException(nameof(onHit), onHit, "A hit bounces, sticks or dies.");
        }

        return emitter.Then(new CollideNode(
            ParticleChecks.Fraction(bounce, nameof(bounce), 1f), ParticleChecks.Fraction(friction, nameof(friction), 1f), onHit));
    }

    /// <summary>
    /// Starts <paramref name="perHit"/> of another simulated emitter's particles where each particle hits the floor from
    /// <see cref="ParticleMotion.Bounce"/> or the scene from <see cref="Collide"/>, such as a splash where rain lands.
    /// They start at the emitter's start, in the same frame. A particle resting on something doesn't count as a hit.
    /// </summary>
    public static ParticleEmitter OnHit(this ParticleEmitter parent, ParticleEmitter emitter, int perHit = 1)
    {
        ParticleChecks.NeedsSimulated(parent, nameof(OnHit));
        if (!parent.Nodes.ToArray().Any(node => node is FloorNode or CollideNode))
        {
            throw new InvalidOperationException("OnHit needs something to hit: call .Collide(…) or .Bounce(…) before .OnHit(…).");
        }

        return parent.Then(new OnHitNode(Event(emitter, nameof(OnHit)), PerEvent(perHit, nameof(perHit))));
    }

    /// <summary>
    /// Starts <paramref name="perDeath"/> of another simulated emitter's particles where each particle dies, such as smoke
    /// where a firework spark burns out.
    /// </summary>
    public static ParticleEmitter OnDeath(this ParticleEmitter parent, ParticleEmitter emitter, int perDeath = 1)
    {
        ParticleChecks.NeedsSimulated(parent, nameof(OnDeath));
        return parent.Then(new OnDeathNode(Event(emitter, nameof(OnDeath)), PerEvent(perDeath, nameof(perDeath))));
    }

    private static ParticleEmitter Event(ParticleEmitter emitter, string node)
    {
        ArgumentNullException.ThrowIfNull(emitter);
        if (!emitter.IsSimulated)
        {
            throw new ArgumentException($"{node}'s emitter must be simulated too: call .Simulated() on it.", nameof(emitter));
        }

        if (emitter.Settings.Model is not null)
        {
            throw new ArgumentException($"{node}'s emitter can't be drawn as models: only an emitter of its own draws models.", nameof(emitter));
        }

        return !emitter.Settings.Ribbon
            ? emitter
            : throw new ArgumentException(
                $"{node}'s emitter can't be a ribbon: its particles start at different places, so a ribbon would join them up.", nameof(emitter));
    }

    private static int PerEvent(int count, string name) =>
        count is >= 1 and <= MostPerEvent
            ? count
            : throw new ArgumentOutOfRangeException(name, count, $"Each event starts 1 to {MostPerEvent} particles.");
}
