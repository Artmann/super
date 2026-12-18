using System.Numerics;
using Rendition.Gpu;

namespace Rendition;

/// <summary>
/// The placings of the simulated pools drawn as models: <c>particle_write.comp</c> writes one for each slot of such a
/// pool, and <see cref="AddPlaced"/> hands them on as placed draws of the pool's model.
/// </summary>
internal sealed class PoolModels(GpuDevice gpu, int capacity) : IDisposable
{
    /// <summary>How far from its emitter a particle drawn as a model is still drawn, in metres.</summary>
    public const float Reach = 10_000f;

    private readonly List<(PoolRange Range, Vector3 Center, DrawItem[] Parts)> _drawn = [];
    private readonly BufferId _placeholder = gpu.CreateBuffer(new BufferDescription(PlacedDraw.PlacingSize, BufferUsage.Storage));

    /// <summary>
    /// The placings, one for each slot, made the first time a pool draws models. A slot with no particle drawn is all
    /// zeros.
    /// </summary>
    public BufferId? Placings { get; private set; }

    /// <summary>The size of <see cref="Placings"/> in bytes, a placing for every slot.</summary>
    public int Size => capacity * PlacedDraw.PlacingSize;

    /// <summary>
    /// The buffer the write pass binds for <paramref name="jobs"/>: <see cref="Placings"/>, made when a job first draws
    /// models, and a placeholder till then.
    /// </summary>
    public BufferId BufferFor(ReadOnlySpan<GpuJob> jobs)
    {
        if (Placings is { } made)
        {
            return made;
        }

        foreach (var job in jobs)
        {
            if (Draws(job))
            {
                Placings = gpu.CreateBuffer(new BufferDescription(Size, BufferUsage.Storage | BufferUsage.CopySource));
                return Placings.Value;
            }
        }

        return _placeholder;
    }

    /// <summary>Whether a job draws its particles as models.</summary>
    public static bool Draws(in GpuJob job) => ((int)job.SpriteIds.Z & Particle.Model) != 0;

    /// <summary>Takes the pools of this frame's <paramref name="work"/> whose jobs draw models and have their model's parts.</summary>
    public void Take(ReadOnlySpan<PoolWork> work, ReadOnlySpan<GpuJob> jobs)
    {
        _drawn.Clear();
        for (int i = 0; i < jobs.Length; i++)
        {
            if (Draws(jobs[i]) && work[i].Model is { } parts)
            {
                _drawn.Add((work[i].Range, work[i].Transform.Translation, parts));
            }
        }
    }

    /// <summary>
    /// Adds a placed draw for each part of each pool <see cref="Take"/> took, drawing its slots from
    /// <paramref name="placings"/>, the handle of <see cref="Placings"/>, while <paramref name="into"/> has fewer than
    /// <paramref name="most"/>. A copy can stand anywhere within <see cref="Reach"/> of its emitter.
    /// </summary>
    public void AddPlaced(List<PlacedDraw> into, StorageBufferHandle placings, int most)
    {
        foreach (var (range, center, parts) in _drawn)
        {
            foreach (var part in parts)
            {
                if (into.Count >= most)
                {
                    return;
                }

                into.Add(new PlacedDraw(part, placings, range.Count, new Vector4(center, Reach)) { First = range.First });
            }
        }
    }

    public void Dispose()
    {
        gpu.Destroy(_placeholder);
        if (Placings is { } placings)
        {
            gpu.Destroy(placings);
        }
    }
}
