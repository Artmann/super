using System.Numerics;

namespace Super;

/// <summary>
/// Cuts space into square cells with a key each, for an <see cref="IKeyedRelation{TFirst, TSecond}"/> about distance:
/// file each entity under the cell it's in, and look in the cells within reach.
/// </summary>
public static class Cells
{
    // 21 bits for each axis. Cells millions apart share a key, which only means a few more to look at.
    private const int Bits = 21;
    private const long Mask = (1L << Bits) - 1;

    /// <summary>The key of the cell <paramref name="position"/> is in, for cells <paramref name="size"/> wide.</summary>
    public static long Key(Vector3 position, float size) =>
        Key(Index(position.X, size), Index(position.Y, size), Index(position.Z, size));

    /// <inheritdoc cref="Key(Vector3, float)"/>
    public static long Key(Vector2 position, float size) => Key(Index(position.X, size), Index(position.Y, size), 0);

    /// <summary>Adds the key of every cell that has a point within <paramref name="reach"/> of <paramref name="position"/> along each axis.</summary>
    public static void Around(Vector3 position, float reach, float size, List<long> keys)
    {
        int lastZ = Index(position.Z + reach, size);
        for (int z = Index(position.Z - reach, size); z <= lastZ; z++)
        {
            Around(new Vector2(position.X, position.Y), reach, size, z, keys);
        }
    }

    /// <inheritdoc cref="Around(Vector3, float, float, List{long})"/>
    public static void Around(Vector2 position, float reach, float size, List<long> keys) => Around(position, reach, size, 0, keys);

    private static void Around(Vector2 position, float reach, float size, int z, List<long> keys)
    {
        int lastX = Index(position.X + reach, size);
        int lastY = Index(position.Y + reach, size);
        for (int y = Index(position.Y - reach, size); y <= lastY; y++)
        {
            for (int x = Index(position.X - reach, size); x <= lastX; x++)
            {
                keys.Add(Key(x, y, z));
            }
        }
    }

    private static int Index(float metres, float size) => (int)MathF.Floor(metres / size);

    private static long Key(int x, int y, int z) => ((x & Mask) << (2 * Bits)) | ((y & Mask) << Bits) | (z & Mask);
}
