using Rendition.Gpu;

namespace Rendition;

/// <summary>
/// The placed draws a frame plans: the game's own, then a draw for each part of each pool of simulated particles drawn
/// as models, from the placings the pools wrote the frame before. Parts with a transparent material are left out, as
/// are any past <see cref="PlacedDraw.MaxPerFrame"/>.
/// </summary>
internal sealed class ParticlePlacings(SceneStores stores, RendererStorageBuffers buffers)
{
    private readonly List<PlacedDraw> _all = [];
    private readonly List<PlacedDraw> _models = [];
    private (BufferId Buffer, StorageBufferHandle Handle)? _adopted;

    /// <summary>The game's <paramref name="placed"/> draws, then the models <paramref name="pools"/> wrote.</summary>
    public ReadOnlySpan<PlacedDraw> With(ReadOnlySpan<PlacedDraw> placed, SimulatedParticles pools)
    {
        if (pools.Models.Placings is not { } buffer)
        {
            return placed;
        }

        if (_adopted is not { } adopted || adopted.Buffer != buffer)
        {
            adopted = (buffer, buffers.Adopt(buffer, pools.Models.Size));
            _adopted = adopted;
        }

        _models.Clear();
        pools.Models.AddPlaced(_models, adopted.Handle, PlacedDraw.MaxPerFrame - placed.Length);
        if (_models.Count == 0)
        {
            return placed;
        }

        _all.Clear();
        _all.AddRange(placed);
        foreach (var draw in _models)
        {
            if ((stores.Resources.Materials[draw.Part.Material].Flags & MaterialFlags.Transparent) == 0)
            {
                _all.Add(draw);
            }
        }

        return System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_all);
    }
}
