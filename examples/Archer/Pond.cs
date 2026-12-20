using System.Numerics;
using Rendition;
using Super;
using Super.Terrain;

namespace Archer;

/// <summary>
/// The pond in the clearing: a hollow in the ground, finer ground round it so the shore is a smooth curve, and a sheet
/// of water whose vertex shader lifts it into a slow swell.
/// </summary>
public static class Pond
{
    // The water lies a little below the ground around the hollow, so its square corners are under the grass.
    private static readonly Vector3 Middle = new(5.5f, -0.14f, 10f);
    private const float Radius = 3.2f;
    private const float Depth = 0.6f;

    // Where the hollow is as deep as the water lies low, so where the water meets the ground.
    private const float Shore = 2.87f;

    // How wide the dark, wet ground round the water is.
    private const float DampBand = 0.9f;
    private const float SwellHeight = 0.007f;
    private const float RippleSteepness = 0.018f;

    // The square of ground the pond lies in, which gets a finer grid than the rest.
    private const float FineSpacing = 0.125f;
    private const int FineQuads = 128;

    /// <summary>Where the pond is for the ground's shader: its middle in x and z, its shore and the damp band's width.</summary>
    public static Vector4 Bank => new(Middle.X, Middle.Z, Shore, DampBand);

    /// <summary>How far the pond lowers the ground at a place, in metres. pond_waves.glsl's pondDepth does the same sum.</summary>
    public static float Hollow(float x, float z)
    {
        float rim = Math.Clamp((FromMiddle(x, z) - Radius * 0.45f) / (Radius * 0.65f), 0f, 1f);
        return Depth * (1f - rim * rim * (3f - 2f * rim));
    }

    /// <summary>Whether a place is in the water, where nothing is planted. Plants grow right up to the shore.</summary>
    public static bool Covers(Vector3 at) => FromMiddle(at.X, at.Z) < Shore + 0.1f;

    /// <summary>
    /// Every chunk of the ground, <paramref name="chunks"/> each way from the origin. The chunk the pond lies in, the one
    /// from the origin, is a fine grid round the pond and three plain quarters in its place. The ground is flat where
    /// they meet, so the different grids leave no gaps.
    /// </summary>
    public static IEnumerable<GeneratedMesh> Ground(Heightfield field, int chunks, int chunkQuads, Surface ground, float uvPerMetre)
    {
        for (int z = -chunks; z < chunks; z++)
        {
            for (int x = -chunks; x < chunks; x++)
            {
                if (x != 0 || z != 0)
                {
                    yield return field.Chunk(x, z, chunkQuads, ground, uvPerMetre);
                }
            }
        }

        var fine = new Heightfield(field.Height, FineSpacing);
        int half = chunkQuads / 2;
        yield return fine.Chunk(0, 0, FineQuads, ground, uvPerMetre);
        yield return field.Chunk(1, 0, half, ground, uvPerMetre);
        yield return field.Chunk(0, 1, half, ground, uvPerMetre);
        yield return field.Chunk(1, 1, half, ground, uvPerMetre);
    }

    public static (GeneratedMesh Mesh, Matrix4x4 Transform) Water(Content content)
    {
        var water = new Surface
        {
            // The silt in deep water. The bed shows through the shallows in BedColor.
            Color = new Vector3(0.012f, 0.03f, 0.024f),
            Roughness = 0.03f,
            Shader = new SurfaceShader(content.Shader("pond"))
            {
                Parameters =
                [
                    new Vector4(SwellHeight, RippleSteepness, -Middle.Y, 0f),
                    new Vector4(Middle.X, Middle.Z, Radius, Depth),
                    new Vector4(0.12f, 0.09f, 0.045f, 0f),
                ],
            },
        };
        float width = Radius * 2.4f;
        return (Shapes.Plane(new Vector2(width, width), subdivisions: 96, water), Matrix4x4.CreateTranslation(Middle));
    }

    private static float FromMiddle(float x, float z) => new Vector2(x - Middle.X, z - Middle.Z).Length();
}
