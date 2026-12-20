using System.Runtime.InteropServices;
using Rendition;

namespace Super;

/// <summary>
/// Resolves named particle sprites into GPU texture slots without modifying the game's frame description, and the models
/// simulated particles are drawn as into their parts.
/// </summary>
internal sealed class ParticleTextureBindings
{
    private Particle[] _mapped = [];
    private readonly SimulatedModelParts _models = new();
    private readonly SimulatedSprites _sprites = new();

    /// <summary>The list's simulated draws with their sprites' slots on the GPU, and those drawn as models given their parts.</summary>
    public ReadOnlySpan<SimulatedParticleDraw> ResolveSimulated(ParticleDrawList list, UploadedItems items, Content content)
    {
        foreach (ref var draw in CollectionsMarshal.AsSpan(list.Simulated))
        {
            draw = draw with { Program = _sprites.Resolve(draw.Program, items, content) };
        }

        return _models.Resolve(list, items, content);
    }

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
