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
}
