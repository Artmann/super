using System.Numerics;
using Super;

namespace Terrain;

/// <summary>
/// The ground's four layers, sand, grass, rock and snow, each a colour and a normal map, made in code and kept in two
/// texture arrays that the terrain shader picks between.
/// </summary>
internal sealed record GroundLayers(TextureArrayRef Colors, TextureArrayRef Normals)
{
    private const int LayerSize = 64;

    /// <summary>Makes the layers from <paramref name="looks"/>.</summary>
    public static GroundLayers Make(Content content, RandomStream looks)
    {
        TextureRef[] colorLayers =
        [
            content.Texture(ColorLayer(looks, new Vector3(0.66f, 0.58f, 0.40f), 0.05f)),
            content.Texture(ColorLayer(looks, new Vector3(0.30f, 0.40f, 0.15f), 0.08f)),
            content.Texture(ColorLayer(looks, new Vector3(0.44f, 0.42f, 0.40f), 0.14f)),
            content.Texture(ColorLayer(looks, new Vector3(0.93f, 0.95f, 0.98f), 0.02f)),
        ];
        TextureRef[] bumpLayers =
        [
            content.Texture(BumpLayer(looks, 0.015f, 3), TextureKind.Linear, normalMap: true),
            content.Texture(BumpLayer(looks, 0.02f, 7), TextureKind.Linear, normalMap: true),
            content.Texture(BumpLayer(looks, 0.12f, 2), TextureKind.Linear, normalMap: true),
            content.Texture(BumpLayer(looks, 0.015f, 4), TextureKind.Linear, normalMap: true),
        ];
        var layers = new GroundLayers(content.TextureArray(colorLayers), content.TextureArray(bumpLayers));

        // The arrays keep their own copy of each layer, so the single textures need not
        // take texture slots as well.
        foreach (var layer in colorLayers)
        {
            content.Unload(layer);
        }

        foreach (var layer in bumpLayers)
        {
            content.Unload(layer);
        }

        return layers;
    }

    private static GeneratedTexture ColorLayer(RandomStream stream, Vector3 color, float grain)
    {
        var mottle = Tileable(stream, 4);
        return GeneratedTexture.From(LayerSize, LayerSize, (column, row) =>
        {
            float shade = (0.92f + mottle[row * LayerSize + column] * 0.16f) * (1f + stream.Between(-grain, grain));
            return new Color(color.X * shade, color.Y * shade, color.Z * shade);
        });
    }

    /// <summary>A normal map of gentle random bumps, so each layer catches light its own way.</summary>
    private static GeneratedTexture BumpLayer(RandomStream stream, float strength, int bumpsAcross)
    {
        var heights = Tileable(stream, bumpsAcross);

        // The slope is taken over two pixels, so twice the strength gives the bumps the height they had.
        return GeneratedTexture.NormalsFromHeights(LayerSize, LayerSize, (column, row) => heights[row * LayerSize + column], strength * LayerSize * 2f);
    }

    /// <summary>
    /// Smooth random values over the texture that wrap at its edges, so the tiles meet
    /// without a seam. There are this many bumps across the texture.
    /// </summary>
    private static float[] Tileable(RandomStream stream, int cells)
    {
        var lattice = new float[cells * cells];
        for (int i = 0; i < lattice.Length; i++)
        {
            lattice[i] = stream.Float();
        }

        var values = new float[LayerSize * LayerSize];
        for (int row = 0; row < LayerSize; row++)
        {
            for (int column = 0; column < LayerSize; column++)
            {
                float x = column * cells / (float)LayerSize;
                float y = row * cells / (float)LayerSize;
                int cellX = (int)x;
                int cellY = (int)y;
                float fx = Smooth(x - cellX);
                float fy = Smooth(y - cellY);
                int nextX = (cellX + 1) % cells;
                int nextY = (cellY + 1) % cells;
                float top = Lerp(lattice[cellY * cells + cellX], lattice[cellY * cells + nextX], fx);
                float bottom = Lerp(lattice[nextY * cells + cellX], lattice[nextY * cells + nextX], fx);
                values[row * LayerSize + column] = Lerp(top, bottom, fy);
            }
        }

        return values;
    }

    private static float Smooth(float t) => t * t * (3f - 2f * t);

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
