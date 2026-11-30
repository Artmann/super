using System.Numerics;
using Rendition;

namespace Super.Cook.Models;

/// <summary>
/// The UV islands of a mesh, the triangles joined by shared UVs, and how to scale each to metres. A quick unwrap such as
/// Blender's Smart UV Project packs its islands at whatever scale fits, so one texture lands on each at a different size.
/// </summary>
internal static class UvIslands
{
    /// <summary>
    /// Which island each vertex is in, by an id shared by the island's vertices. Triangles join the vertices they use,
    /// and vertices with the same place and UV are joined too, since a file may split them where nothing else differs.
    /// <paramref name="triangles"/> index the whole model, so <paramref name="baseVertex"/> is taken off each.
    /// </summary>
    public static int[] Find(ReadOnlySpan<Vertex> vertices, ReadOnlySpan<uint> triangles, uint baseVertex)
    {
        var parent = new int[vertices.Length];
        for (int i = 0; i < parent.Length; i++)
        {
            parent[i] = i;
        }

        var seen = new Dictionary<(Vector3, Vector2), int>();
        for (int i = 0; i < vertices.Length; i++)
        {
            var key = (vertices[i].Position, vertices[i].Uv);
            if (seen.TryGetValue(key, out int same))
            {
                Join(parent, same, i);
            }
            else
            {
                seen.Add(key, i);
            }
        }

        for (int t = 0; t + 2 < triangles.Length; t += 3)
        {
            int a = (int)(triangles[t] - baseVertex);
            Join(parent, a, (int)(triangles[t + 1] - baseVertex));
            Join(parent, a, (int)(triangles[t + 2] - baseVertex));
        }

        for (int i = 0; i < parent.Length; i++)
        {
            parent[i] = Root(parent, i);
        }

        return parent;
    }

    /// <summary>
    /// Scales each island about the centre of its UVs by the square root of its surface area over its UV area, so a
    /// metre of surface covers one unit of UV. An island with no UV area, or no surface, is left as it is.
    /// </summary>
    public static void ToMetres(Span<Vertex> vertices, ReadOnlySpan<uint> triangles, uint baseVertex, int[] islands)
    {
        var areas = new Dictionary<int, (double Surface, double Uv)>();
        for (int t = 0; t + 2 < triangles.Length; t += 3)
        {
            int a = (int)(triangles[t] - baseVertex), b = (int)(triangles[t + 1] - baseVertex), c = (int)(triangles[t + 2] - baseVertex);
            var (pa, pb, pc) = (vertices[a].Position, vertices[b].Position, vertices[c].Position);
            var (ua, ub, uc) = (vertices[a].Uv, vertices[b].Uv, vertices[c].Uv);
            double surface = Vector3.Cross(pb - pa, pc - pa).Length() / 2.0;
            double uv = Math.Abs(Cross(ub - ua, uc - ua)) / 2.0;
            areas.TryGetValue(islands[a], out var sum);
            areas[islands[a]] = (sum.Surface + surface, sum.Uv + uv);
        }

        var bounds = new Dictionary<int, (Vector2 Min, Vector2 Max)>();
        for (int i = 0; i < vertices.Length; i++)
        {
            var uv = vertices[i].Uv;
            bounds[islands[i]] = bounds.TryGetValue(islands[i], out var box)
                ? (Vector2.Min(box.Min, uv), Vector2.Max(box.Max, uv))
                : (uv, uv);
        }

        for (int i = 0; i < vertices.Length; i++)
        {
            if (!areas.TryGetValue(islands[i], out var area) || area.Uv < 1e-12 || area.Surface < 1e-12)
            {
                continue;
            }

            float scale = (float)Math.Sqrt(area.Surface / area.Uv);
            var box = bounds[islands[i]];
            var centre = (box.Min + box.Max) / 2f;
            vertices[i].Uv = centre + (vertices[i].Uv - centre) * scale;
        }
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    private static void Join(int[] parent, int a, int b)
    {
        int rootA = Root(parent, a), rootB = Root(parent, b);
        if (rootA != rootB)
        {
            parent[rootB] = rootA;
        }
    }

    private static int Root(int[] parent, int i)
    {
        while (parent[i] != i)
        {
            parent[i] = parent[parent[i]];
            i = parent[i];
        }

        return i;
    }
}
