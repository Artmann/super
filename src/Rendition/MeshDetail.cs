using System.Numerics;

namespace Rendition;

/// <summary>A simpler version of a part, and how far its surface may stray, in the model's units.</summary>
internal readonly record struct DetailLevel(uint FirstIndex, uint IndexCount, float Error);

/// <summary>
/// The sphere around a part, in the model's units, and its simpler versions, finest first. <see cref="MinY"/> is
/// its lowest height, where the wind sways nothing.
/// </summary>
internal readonly record struct PartDetail(Vector3 Center, float Radius, DetailLevel[] Levels, float MinY = 0f, Vector3 HalfSize = default)
{
    /// <summary>
    /// The part with its ball <paramref name="scale"/> times as large, for a model whose bones can move it out of the
    /// ball it was made with, and <paramref name="reach"/> larger, for one whose morph targets move its vertices that far.
    /// Nothing says where they move it, so a part grown this way has no box.
    /// </summary>
    public PartDetail Grown(float scale, float reach = 0f) =>
        scale == 1f && reach == 0f ? this : this with { Radius = (Radius + reach) * scale, HalfSize = default };

    public Vector3 WorldHalfSize(in DrawItem draw, float scale, float sway)
    {
        // Project the local box onto each world axis once, shared by every light face.
        // Skinned parts use an expanded sphere because their bind-pose box can be too small.
        var m = draw.Transform;
        return HalfSize == default || draw.Bones != default
            ? default
            : Vector3.Abs(new Vector3(m.M11, m.M12, m.M13)) * HalfSize.X
            + Vector3.Abs(new Vector3(m.M21, m.M22, m.M23)) * HalfSize.Y
            + Vector3.Abs(new Vector3(m.M31, m.M32, m.M33)) * HalfSize.Z
            + new Vector3(MathF.Abs(draw.Swim.Amplitude) * scale + sway + 0.0001f);
    }
}

/// <summary>
/// Makes simpler versions of a mesh that use the same vertices, so each is only another
/// run of indices. Vertices that share a grid cell and face the same way merge into one.
/// </summary>
internal static class MeshDetail
{
    // A level has to save this much over the one before it to be worth keeping.
    private const float MaxShareOfPrevious = 0.7f;

    /// <summary>How many grid cells span each level's longest side.</summary>
    private static ReadOnlySpan<int> Divisions => [64, 32, 16, 8];

    /// <summary>Appends the simpler versions of <paramref name="part"/> to <paramref name="indices"/>.</summary>
    public static PartDetail Build(ReadOnlySpan<Vertex> vertices, ReadOnlySpan<uint> part, List<uint> indices)
    {
        var (min, max, center, radius) = Bounds(vertices, part);
        var size = max - min;
        float longest = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
        var levels = new List<DetailLevel>();
        int previous = part.Length;
        foreach (int divisions in Divisions)
        {
            float cell = longest / divisions;
            uint[] simpler = cell > 0f ? Simplify(vertices, part, cell) : [];
            if (simpler.Length == 0 || simpler.Length > previous * MaxShareOfPrevious)
            {
                continue;
            }

            levels.Add(new DetailLevel((uint)indices.Count, (uint)simpler.Length, cell));
            indices.AddRange(simpler);
            previous = simpler.Length;
        }

        return new PartDetail(center, radius, levels.ToArray(), min.Y, (max - min) * .5f);
    }

    /// <summary>The part as it is, with nothing simpler to fall back to.</summary>
    public static PartDetail Full(ReadOnlySpan<Vertex> vertices, ReadOnlySpan<uint> part)
    {
        var (min, max, center, radius) = Bounds(vertices, part);
        return new PartDetail(center, radius, [], min.Y, (max - min) * .5f);
    }

    private static (Vector3 Min, Vector3 Max, Vector3 Center, float Radius) Bounds(
        ReadOnlySpan<Vertex> vertices, ReadOnlySpan<uint> part)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (uint index in part)
        {
            min = Vector3.Min(min, vertices[(int)index].Position);
            max = Vector3.Max(max, vertices[(int)index].Position);
        }

        var center = (min + max) / 2f;
        float radius = 0f;
        foreach (uint index in part)
        {
            radius = MathF.Max(radius, Vector3.Distance(center, vertices[(int)index].Position));
        }

        return (min, max, center, radius);
    }

    /// <summary>Merges vertices on a grid. The triangles that still have three corners are what's left.</summary>
    public static uint[] Simplify(ReadOnlySpan<Vertex> vertices, ReadOnlySpan<uint> indices, float cellSize)
    {
        var (clusterOf, middles) = Cluster(vertices, indices, cellSize);
        var kept = NearestToMiddle(vertices, clusterOf, middles);
        return Triangles(indices, clusterOf, kept);
    }

    /// <summary>
    /// Puts each vertex the indices use in the cluster of its grid cell and facing, and returns each vertex's cluster
    /// and the middle of each cluster.
    /// </summary>
    private static (Dictionary<uint, int> ClusterOf, Vector3[] Middles) Cluster(
        ReadOnlySpan<Vertex> vertices, ReadOnlySpan<uint> indices, float cellSize)
    {
        var cells = new Dictionary<(int X, int Y, int Z, int Facing), int>();
        var clusterOf = new Dictionary<uint, int>();
        var sums = new List<Vector3>();
        var counts = new List<int>();
        foreach (uint index in indices)
        {
            if (clusterOf.ContainsKey(index))
            {
                continue;
            }

            ref readonly var vertex = ref vertices[(int)index];
            var key = CellOf(vertex, cellSize);
            if (!cells.TryGetValue(key, out int cluster))
            {
                cluster = sums.Count;
                cells.Add(key, cluster);
                sums.Add(Vector3.Zero);
                counts.Add(0);
            }

            clusterOf.Add(index, cluster);
            sums[cluster] += vertex.Position;
            counts[cluster]++;
        }

        var middles = new Vector3[sums.Count];
        for (int cluster = 0; cluster < middles.Length; cluster++)
        {
            middles[cluster] = sums[cluster] / counts[cluster];
        }

        return (clusterOf, middles);
    }

    // The grid cell a vertex is in, and which way along each axis it faces.
    private static (int X, int Y, int Z, int Facing) CellOf(in Vertex vertex, float cellSize)
    {
        var cell = vertex.Position / cellSize;
        int facing = (vertex.Normal.X < 0f ? 1 : 0) | (vertex.Normal.Y < 0f ? 2 : 0) | (vertex.Normal.Z < 0f ? 4 : 0);
        return ((int)MathF.Floor(cell.X), (int)MathF.Floor(cell.Y), (int)MathF.Floor(cell.Z), facing);
    }

    /// <summary>Each cluster becomes its real vertex nearest the middle, which brings its own UVs.</summary>
    private static uint[] NearestToMiddle(ReadOnlySpan<Vertex> vertices, Dictionary<uint, int> clusterOf, Vector3[] middles)
    {
        var kept = new uint[middles.Length];
        var nearest = new float[middles.Length];
        Array.Fill(nearest, float.MaxValue);
        foreach (var (index, cluster) in clusterOf)
        {
            float distance = Vector3.DistanceSquared(vertices[(int)index].Position, middles[cluster]);
            if (distance < nearest[cluster] || (distance == nearest[cluster] && index < kept[cluster]))
            {
                nearest[cluster] = distance;
                kept[cluster] = index;
            }
        }

        return kept;
    }

    /// <summary>The triangles whose corners are still in three clusters, each once, made of the kept vertices.</summary>
    private static uint[] Triangles(ReadOnlySpan<uint> indices, Dictionary<uint, int> clusterOf, uint[] kept)
    {
        var simpler = new List<uint>();
        var seen = new HashSet<(int, int, int)>();
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            int a = clusterOf[indices[i]];
            int b = clusterOf[indices[i + 1]];
            int c = clusterOf[indices[i + 2]];
            if (a == b || b == c || a == c)
            {
                continue;
            }

            // Turning the smallest to the front spots repeats and keeps the winding.
            var triangle = a < b && a < c ? (a, b, c) : b < c ? (b, c, a) : (c, a, b);
            if (seen.Add(triangle))
            {
                simpler.Add(kept[a]);
                simpler.Add(kept[b]);
                simpler.Add(kept[c]);
            }
        }

        return simpler.ToArray();
    }
}

/// <summary>Thins a mesh for a use of the game's own, such as a stand-in seen from far away.</summary>
public static class MeshThinning
{
    /// <summary>
    /// The triangles left when the vertices that share a cell of a grid <paramref name="cellSize"/> wide, and face the
    /// same way, merge into one. They index the same <paramref name="vertices"/>.
    /// </summary>
    public static uint[] OnGrid(ReadOnlySpan<Vertex> vertices, ReadOnlySpan<uint> indices, float cellSize) =>
        MeshDetail.Simplify(vertices, indices, cellSize);
}
