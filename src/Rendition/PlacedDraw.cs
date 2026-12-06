using System.Numerics;

namespace Rendition;

/// <summary>
/// A model part drawn once for each placing a compute shader wrote into <paramref name="Placings"/>, a storage
/// buffer of <see cref="PlacedDraw.PlacingSize"/>-byte placings: a column-major model matrix, then a swim as amplitude,
/// body length and phase, and a word left free. <paramref name="Part"/> gives the mesh, its indices, the material and
/// the tint; its transform, swim, bones and the rest are not used. The first <paramref name="Count"/> placings are drawn.
/// <paramref name="Bounds"/> is a ball, its middle in x, y and z and its radius in w, that holds every copy, so a view
/// that can't see it skips the draw.
/// </summary>
public readonly record struct PlacedDraw(DrawItem Part, StorageBufferHandle Placings, int Count, Vector4 Bounds)
{
    /// <summary>The bytes of one placing: a <c>mat4</c> and a <c>vec4</c>.</summary>
    public const int PlacingSize = 80;

    /// <summary>How many placed draws fit in a frame.</summary>
    public const int MaxPerFrame = 64;
}
