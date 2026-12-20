using System.Numerics;

namespace Rendition.Passes;

/// <summary>
/// Chooses the size of each shadowed light's tiles in the shadow atlas: what its look on screen asks for, up to the
/// largest size at which all of them fit, so many lights share the atlas with a coarser shadow each before any of them
/// goes without one. It remembers last frame's sizes, so neither one light's size nor that largest size flips back and
/// forth at a line.
/// </summary>
internal sealed class ShadowTileSizes
{
    private const long Atlas = (long)ShadowTileAtlas.AtlasSize * ShadowTileAtlas.AtlasSize;

    // The share of the atlas the tiles may fill at a larger size than last frame's, so the largest size only goes back
    // up once there is room to spare, and a light coming and going at the line doesn't have every tile drawn again.
    private const float RoomToGrow = 0.75f;

    // Each light's tile size last frame, by key, so a light near the line between two sizes doesn't flip between them.
    private Dictionary<int, int> _last = [];
    private Dictionary<int, int> _next = [];
    private int _largest = ShadowTileAtlas.MaxTile;

    /// <summary>
    /// Writes each kept light's tile size to <paramref name="sizes"/>, 0 for none, the biggest on screen first, and
    /// returns how many texels they take. When even the smallest tiles don't all fit, what's left over is halved until
    /// it fits, and the lights smallest on screen get none. Sorts the shadowed lights by their priority.
    /// </summary>
    public long Choose(ReadOnlySpan<LocalLight> lights, in SeenLights seen, Span<int> sizes)
    {
        sizes[..seen.Kept.Length].Clear();
        seen.Priority.Sort(seen.Shadowed);
        (_last, _next) = (_next, _last);
        _next.Clear();
        foreach (int k in seen.Shadowed)
        {
            sizes[k] = Wanted(lights[seen.Kept[k]].Key, seen.Pixels[k]);
        }

        _largest = LargestThatFits(lights, seen, sizes);
        long free = Atlas;
        foreach (int k in seen.Shadowed)
        {
            ref readonly var light = ref lights[seen.Kept[k]];
            int size = Math.Min(sizes[k], _largest);
            sizes[k] = 0;
            int faces = light.IsSpot ? 1 : 6;
            while (size >= ShadowTileAtlas.MinTile && (long)faces * size * size > free)
            {
                size /= 2;
            }

            if (size < ShadowTileAtlas.MinTile)
            {
                continue;
            }

            free -= (long)faces * size * size;
            sizes[k] = size;
            _next[light.Key] = size;
        }

        return Atlas - free;
    }

    // The size a light's look on screen asks for. Keeping last frame's size while the light is near the line saves a
    // visible jump.
    private int Wanted(int key, float pixels)
    {
        if (_last.TryGetValue(key, out int last) && pixels >= last * 0.4f && pixels <= last * 1.2f)
        {
            return last;
        }

        return Math.Clamp(
            (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(pixels, 1f)), ShadowTileAtlas.MinTile, ShadowTileAtlas.MaxTile);
    }

    // The largest size at which every light's tiles fit together, each no bigger than it wants. The smallest when even
    // that is too much.
    private int LargestThatFits(ReadOnlySpan<LocalLight> lights, in SeenLights seen, ReadOnlySpan<int> wanted)
    {
        for (int largest = ShadowTileAtlas.MaxTile; largest > ShadowTileAtlas.MinTile; largest /= 2)
        {
            long texels = 0;
            foreach (int k in seen.Shadowed)
            {
                int size = Math.Min(wanted[k], largest);
                texels += (lights[seen.Kept[k]].IsSpot ? 1L : 6L) * size * size;
            }

            if (texels <= (largest > _largest ? (long)(Atlas * RoomToGrow) : Atlas))
            {
                return largest;
            }
        }

        return ShadowTileAtlas.MinTile;
    }
}
