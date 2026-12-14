using System.Numerics;
using JoltPhysicsSharp;

namespace Super.Physics;

/// <summary>
/// The grid of points and triangles a <see cref="Cloth.Sheet"/> is made of, row by row from the top left, shared by the
/// soft body that moves it and the mesh that draws it.
/// </summary>
internal static class ClothGrid
{
    /// <summary>The sheet's points at rest in the entity's space, scaled, adding the sewn-on ones to <paramref name="pinned"/>.</summary>
    public static SoftBodySharedSettings.Vertex[] Vertices(in Cloth cloth, Fabric fabric, Vector3 scale, List<uint> pinned)
    {
        int columns = cloth.Columns;
        int rows = cloth.Rows;
        int across = columns + 1;
        int count = across * (rows + 1);
        float area = cloth.Width * scale.X * (cloth.Height + (cloth.Point / 2f)) * scale.Y;
        float invMass = count / (fabric.MassPerSquareMetre * area);
        var vertices = new SoftBodySharedSettings.Vertex[count];
        for (int r = 0; r <= rows; r++)
        {
            for (int c = 0; c <= columns; c++)
            {
                bool pin = (cloth.Pinned & Place(c, r, columns, rows)) != 0;
                vertices[(r * across) + c] = new SoftBodySharedSettings.Vertex(Rest(cloth, c, r) * scale, Vector3.Zero, pin ? 0f : invMass);
                if (pin)
                {
                    pinned.Add((uint)((r * across) + c));
                }
            }
        }

        return vertices;
    }

    /// <summary>
    /// Where point (<paramref name="column"/>, <paramref name="row"/>) is at rest in the entity's space, unscaled. Each
    /// column runs straight down, and the middle ones are longer by as much of <see cref="Cloth.Point"/> as they are
    /// near the middle, so the bottom row comes to a point.
    /// </summary>
    public static Vector3 Rest(in Cloth cloth, int column, int row)
    {
        float across = (float)column / cloth.Columns;
        float length = cloth.Height + (cloth.Point * (1f - MathF.Abs((2f * across) - 1f)));
        return new((-0.5f + across) * cloth.Width, -(float)row / cloth.Rows * length, 0f);
    }

    /// <summary>Two triangles a cell, wound to face +Z.</summary>
    public static SoftBodySharedSettings.Face[] Faces(int columns, int rows)
    {
        int across = columns + 1;
        var faces = new SoftBodySharedSettings.Face[columns * rows * 2];
        int f = 0;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < columns; c++)
            {
                uint topLeft = (uint)((r * across) + c);
                uint topRight = topLeft + 1;
                uint bottomLeft = topLeft + (uint)across;
                uint bottomRight = bottomLeft + 1;
                faces[f++] = new SoftBodySharedSettings.Face(topLeft, bottomLeft, topRight, 0);
                faces[f++] = new SoftBodySharedSettings.Face(topRight, bottomLeft, bottomRight, 0);
            }
        }

        return faces;
    }

    /// <summary>The edges and top corners point (<paramref name="column"/>, <paramref name="row"/>) lies on.</summary>
    private static ClothEdge Place(int column, int row, int columns, int rows)
    {
        var place = ClothEdge.None;
        if (row == 0)
        {
            place |= ClothEdge.Top;
            place |= column == 0 ? ClothEdge.TopLeft : ClothEdge.None;
            place |= column == columns ? ClothEdge.TopRight : ClothEdge.None;
        }

        if (row == rows)
        {
            place |= ClothEdge.Bottom;
        }

        if (column == 0)
        {
            place |= ClothEdge.Left;
        }

        if (column == columns)
        {
            place |= ClothEdge.Right;
        }

        return place;
    }
}
