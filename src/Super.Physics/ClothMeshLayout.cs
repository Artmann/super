namespace Super.Physics;

/// <summary>
/// Where a sheet's drawn vertices go: the order of the points round its edge, and the triangles of its front, back
/// and rim.
/// </summary>
internal static class ClothMeshLayout
{
    /// <summary>The points round the sheet's edge, clockwise as seen from the front: along the top, down the right, back along the bottom and up the left.</summary>
    public static int[] Perimeter(int columns, int rows)
    {
        int across = columns + 1;
        var rim = new int[2 * (columns + rows)];
        int k = 0;
        for (int c = 0; c < columns; c++)
        {
            rim[k++] = c;
        }

        for (int r = 0; r < rows; r++)
        {
            rim[k++] = (r * across) + columns;
        }

        for (int c = columns; c > 0; c--)
        {
            rim[k++] = (rows * across) + c;
        }

        for (int r = rows; r > 0; r--)
        {
            rim[k++] = r * across;
        }

        return rim;
    }

    /// <summary>
    /// Two triangles a cell facing +Z at rest, then the same wound the other way over the back vertices, then two a
    /// step round the <paramref name="rim"/> points, facing out.
    /// </summary>
    public static uint[] Indices(int columns, int rows, int rim)
    {
        var faces = ClothGrid.Faces(columns, rows);
        uint back = (uint)((columns + 1) * (rows + 1));
        var indices = new uint[(faces.Length * 6) + (rim * 6)];
        int half = faces.Length * 3;
        for (int f = 0; f < faces.Length; f++)
        {
            var face = faces[f];
            indices[(f * 3) + 0] = face.Vertex1;
            indices[(f * 3) + 1] = face.Vertex2;
            indices[(f * 3) + 2] = face.Vertex3;
            indices[half + (f * 3) + 0] = back + face.Vertex1;
            indices[half + (f * 3) + 1] = back + face.Vertex3;
            indices[half + (f * 3) + 2] = back + face.Vertex2;
        }

        uint front = back * 2;
        int at = faces.Length * 6;
        for (int k = 0; k < rim; k++)
        {
            uint here = front + (uint)k;
            uint next = front + (uint)((k + 1) % rim);
            uint hereBack = here + (uint)rim;
            uint nextBack = next + (uint)rim;
            indices[at++] = here;
            indices[at++] = next;
            indices[at++] = nextBack;
            indices[at++] = here;
            indices[at++] = nextBack;
            indices[at++] = hereBack;
        }

        return indices;
    }
}
