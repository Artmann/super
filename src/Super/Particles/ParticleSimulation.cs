namespace Super;

/// <summary>
/// Turns an emitter into one whose particles live on the GPU and step every tick, the way Unreal's Niagara and Unity's
/// VFX Graph run theirs, instead of being worked out from their age. See docs/views.md.
/// </summary>
public static class ParticleSimulation
{
    /// <summary>
    /// Keeps the particles on the GPU and steps them every tick. Its count is then how many can be alive at once, and
    /// it takes the nodes that need particles to remember where they were, such as
    /// <see cref="ParticleSpawning.Rate"/>. New particles are born where the emitter is drawn and then move on their own.
    /// </summary>
    public static ParticleEmitter Simulated(this ParticleEmitter emitter) =>
        emitter.With(emitter.Settings with { Simulated = true });

    /// <summary>
    /// Draws the particles as one ribbon, as Niagara's ribbon renderer does: each particle is a strip back to the one born
    /// just before it, always facing the camera, as wide as the particle's size and its opacity, so
    /// <see cref="ParticleLooks.Size"/> tapers it and <see cref="ParticleLooks.Fade"/> fades its tail. Born at a moving
    /// emitter, they leave a trail, such as a sword's swing or a comet's tail. A sprite is drawn along each strip.
    /// </summary>
    public static ParticleEmitter Ribbon(this ParticleEmitter emitter)
    {
        ParticleChecks.NeedsSimulated(emitter, nameof(Ribbon));
        return emitter.With(emitter.Settings with { Ribbon = true });
    }
}
