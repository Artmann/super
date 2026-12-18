using Rendition;

namespace Super;

/// <summary>
/// Resolves named particle sprites into GPU texture slots without modifying the game's frame description, and the models
/// simulated particles are drawn as into their parts.
/// </summary>
internal sealed class ParticleTextureBindings
{
    private Particle[] _mapped = [];

    /// <summary>The parts of the simulated emitters drawn as models.</summary>
    public SimulatedModelParts Models { get; } = new();

    public ReadOnlySpan<Particle> Resolve(ReadOnlySpan<Particle> particles, UploadedItems items, Content content)
    {
        particles = particles[..Math.Min(particles.Length, Particle.MaxPerFrame)];
        for (int i = 0; i < particles.Length; i++)
        {
            if (particles[i].SpriteIndex != 0)
            {
                return ResolveFrom(particles, i, items, content);
            }
        }

        return particles;
    }

    private ReadOnlySpan<Particle> ResolveFrom(ReadOnlySpan<Particle> particles, int first, UploadedItems items, Content content)
    {
        if (_mapped.Length < particles.Length)
        {
            Array.Resize(ref _mapped, Math.Max(particles.Length, _mapped.Length * 2));
        }

        particles.CopyTo(_mapped);
        var result = _mapped.AsSpan(0, particles.Length);
        for (int i = first; i < result.Length; i++)
        {
            ref var particle = ref result[i];
            if (particle.SpriteIndex != 0)
            {
                particle.SpriteIndex = items.Require<TextureOnGpu>(particle.SpriteIndex - 1, particle.SpriteGeneration, content).Handle.Index + 1;
            }
        }

        return result;
    }
}
