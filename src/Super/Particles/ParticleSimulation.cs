using System.Numerics;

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
        NotBoth(emitter.Settings.Model is not null);
        return emitter.With(emitter.Settings with { Ribbon = true });
    }

    /// <summary>
    /// Draws each particle as a copy of <paramref name="model"/>, lit and casting the sun's shadow like any model, as
    /// Niagara's mesh renderer and the VFX Graph's mesh output do: debris, coins or leaves. <see cref="ParticleLooks.Size"/>
    /// scales each copy and its turn spins it about an axis of its own; <paramref name="color"/> tints every copy, as
    /// <see cref="ViewShaderInputs.Placed"/> tints copies placed by a compute shader. The copies are drawn a frame after
    /// the particles move. See docs/views.md.
    /// </summary>
    public static ParticleEmitter Model(this ParticleEmitter emitter, ModelRef model, Vector3? color = null)
    {
        ParticleChecks.NeedsSimulated(emitter, nameof(Model));
        NotBoth(emitter.Settings.Ribbon);
        if (color is { } tint)
        {
            ParticleChecks.NotNegative(tint, nameof(color));
        }

        return emitter.With(emitter.Settings with { Model = (model, color) });
    }

    private static void NotBoth(bool other)
    {
        if (other)
        {
            throw new InvalidOperationException("An emitter is drawn as a ribbon or as models, not both.");
        }
    }
}
