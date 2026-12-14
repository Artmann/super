using System.Numerics;
using Rendition;

namespace Super.Physics;

/// <summary>
/// A <see cref="ClothRope"/>'s triangles for drawing: a tube round each roped edge of a sheet, through the edge's
/// points, written every frame from where the points are. The arrays are made once, so writing allocates nothing.
/// </summary>
internal sealed class ClothRopeMesh
{
    /// <summary>The corners round the rope.</summary>
    private const int Sides = 8;

    private readonly float _radius;
    private readonly int[][] _edges;
    private readonly Vertex[] _vertices;
    private readonly uint[] _indices;

    public ClothRopeMesh(Cloth cloth, ClothRope rope, DynamicMesh dynamic)
    {
        Dynamic = dynamic;
        _radius = rope.Radius;
        _edges = Edges(cloth.Columns, cloth.Rows, rope.Edges);
        int rings = 0;
        foreach (var edge in _edges)
        {
            rings += edge.Length;
        }

        _vertices = new Vertex[rings * (Sides + 1)];
        _indices = Indices(_edges);
    }

    /// <summary>The mesh the renderer draws.</summary>
    public DynamicMesh Dynamic { get; }

    /// <summary>Works out a ring of vertices round each edge point from the sheet's <paramref name="points"/> and <paramref name="normals"/>, and writes them.</summary>
    public void Write(ReadOnlySpan<Vector3> points, ReadOnlySpan<Vector3> normals)
    {
        float turn = 2f * MathF.PI * _radius;
        int v = 0;
        foreach (var edge in _edges)
        {
            float travelled = 0f;
            for (int k = 0; k < edge.Length; k++)
            {
                var point = points[edge[k]];
                if (k > 0)
                {
                    travelled += Vector3.Distance(points[edge[k - 1]], point);
                }

                var along = points[edge[Math.Min(k + 1, edge.Length - 1)]] - points[edge[Math.Max(k - 1, 0)]];
                along = along.LengthSquared() > 1e-20f ? Vector3.Normalize(along) : Vector3.UnitX;
                var up = normals[edge[k]] - (along * Vector3.Dot(normals[edge[k]], along));
                up = up.LengthSquared() > 1e-20f ? Vector3.Normalize(up) : Vector3.Normalize(Vector3.Cross(along, Vector3.UnitY) + (Vector3.UnitZ * 1e-6f));
                var side = Vector3.Cross(along, up);
                for (int s = 0; s <= Sides; s++)
                {
                    float angle = 2f * MathF.PI * s / Sides;
                    var outward = (up * MathF.Cos(angle)) + (side * MathF.Sin(angle));
                    _vertices[v++] = new Vertex(point + (outward * _radius), outward, new Vector4(along, 1f), new Vector2((float)s / Sides, travelled / turn));
                }
            }
        }

        Dynamic.Write(_vertices, _indices);
    }

    /// <summary>The points along each edge in <paramref name="roped"/>, in order, row by row from the top left as the grid is.</summary>
    private static int[][] Edges(int columns, int rows, ClothEdge roped)
    {
        int across = columns + 1;
        var edges = new List<int[]>(4);
        if ((roped & ClothEdge.Top) != 0)
        {
            edges.Add(Line(columns + 1, c => c));
        }

        if ((roped & ClothEdge.Bottom) != 0)
        {
            edges.Add(Line(columns + 1, c => (rows * across) + c));
        }

        if ((roped & ClothEdge.Left) != 0)
        {
            edges.Add(Line(rows + 1, r => r * across));
        }

        if ((roped & ClothEdge.Right) != 0)
        {
            edges.Add(Line(rows + 1, r => (r * across) + columns));
        }

        return [.. edges];
    }

    private static int[] Line(int length, Func<int, int> point)
    {
        var line = new int[length];
        for (int k = 0; k < length; k++)
        {
            line[k] = point(k);
        }

        return line;
    }

    /// <summary>Two triangles for each side of each step along each edge, facing out of the rope.</summary>
    private static uint[] Indices(int[][] edges)
    {
        var indices = new List<uint>();
        uint start = 0;
        foreach (var edge in edges)
        {
            for (int k = 0; k + 1 < edge.Length; k++)
            {
                uint ring = start + (uint)(k * (Sides + 1));
                uint next = ring + Sides + 1;
                for (uint s = 0; s < Sides; s++)
                {
                    indices.Add(ring + s);
                    indices.Add(ring + s + 1);
                    indices.Add(next + s);
                    indices.Add(ring + s + 1);
                    indices.Add(next + s + 1);
                    indices.Add(next + s);
                }
            }

            start += (uint)(edge.Length * (Sides + 1));
        }

        return [.. indices];
    }
}
