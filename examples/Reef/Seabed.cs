using Super;
using Super.Terrain;

namespace Reef;

/// <summary>The rolling sand. Fish and coral ask it for the ground's height.</summary>
internal static class Seabed
{
    private const float Size = 320f;
    private const int Quads = 220;

    /// <summary>No point on the seabed is higher than this, the sum of the waves in <see cref="Height"/>.</summary>
    public const float Highest = 3.6f;

    public static float Height(float x, float z) =>
        2.2f * MathF.Sin(x * 0.045f + 1f) * MathF.Cos(z * 0.038f)
        + 1.1f * MathF.Sin(x * 0.11f + z * 0.07f)
        + 0.3f * MathF.Sin(x * 0.31f - z * 0.27f);

    /// <summary>
    /// The seabed's four meshes, a quarter each round the origin, with UVs laid so <paramref name="sand"/> repeats every
    /// <see cref="Surface.TileWidth"/> metres.
    /// </summary>
    public static IEnumerable<GeneratedMesh> Chunks(Surface sand)
    {
        var field = new Heightfield(Height, Size / Quads);
        for (int z = -1; z <= 0; z++)
        {
            for (int x = -1; x <= 0; x++)
            {
                yield return field.Chunk(x, z, Quads / 2, sand, 1f / (sand.TileWidth ?? 1f));
            }
        }
    }
}
