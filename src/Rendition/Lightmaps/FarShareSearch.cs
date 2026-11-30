using System.Numerics;
using System.Runtime.InteropServices;

namespace Rendition;

/// <summary>Two triangles of one chart touching one texel while far apart on the surface, and how far.</summary>
internal readonly record struct FarShare(int A, int B, int X, int Y, double Distance);

/// <summary>
/// Finds two triangles of one chart that touch the same texel but are too far apart on the surface to be neighbours.
/// For each triangle it takes the point nearest the texel's middle and finds where that is on the surface. Neighbours
/// put those within a texel and a half of each other, so they are far apart when more than
/// <see cref="NeighbourReach"/> texels of either triangle's largest stretch lie between them. Triangles with no area,
/// on the surface or in the UVs, are left out.
/// </summary>
internal sealed class FarShareSearch
{
    /// <summary>
    /// Two triangles of one chart touching one texel are neighbours when their points there are within this many
    /// texels of the more stretched one's surface; neighbours are within about 1.5.
    /// </summary>
    private const double NeighbourReach = 4.0;

    /// <summary>Per corner, where it is on the surface.</summary>
    private readonly Vector3D[] positions;
    private readonly int[] chartOf;
    private readonly int size;

    /// <summary>Per corner, its UV in texels.</summary>
    private readonly double[] xs;
    private readonly double[] ys;

    /// <summary>Metres per texel along each triangle's most stretched direction, or NaN to leave it out.</summary>
    private readonly double[] stretch;

    private FarShareSearch(Vector3[] cornerPositions, Vector2[] cornerUvs, int[] chartOf, int size)
    {
        positions = new Vector3D[cornerPositions.Length];
        for (int corner = 0; corner < cornerPositions.Length; corner++)
        {
            positions[corner] = new Vector3D(cornerPositions[corner]);
        }

        this.chartOf = chartOf;
        this.size = size;
        xs = new double[cornerUvs.Length];
        ys = new double[cornerUvs.Length];
        for (int corner = 0; corner < cornerUvs.Length; corner++)
        {
            xs[corner] = cornerUvs[corner].X * (double)size;
            ys[corner] = cornerUvs[corner].Y * (double)size;
        }

        var (_, zero) = UnwrapMesh.Areas(cornerPositions);
        stretch = new double[zero.Length];
        for (int t = 0; t < zero.Length; t++)
        {
            stretch[t] = zero[t] ? double.NaN : Stretch(t * 3);
        }
    }

    /// <summary>
    /// Every two triangles of one chart, A before B, that touch the same texel at <paramref name="size"/> but are too
    /// far apart on the surface to be neighbours, texel by texel, row by row; or only the first when
    /// <paramref name="firstOnly"/>.
    /// </summary>
    public static List<FarShare> Find(Vector3[] cornerPositions, Vector2[] cornerUvs, int[] chartOf, bool firstOnly, int size)
    {
        var search = new FarShareSearch(cornerPositions, cornerUvs, chartOf, size);
        var shared = search.SharedTexels();
        var found = new List<FarShare>();
        var triangles = new List<int>();
        var points = new List<Vector3D>();
        for (int i = 0; i < shared.Length;)
        {
            int texel = (int)(shared[i] >> 32);
            triangles.Clear();
            for (; i < shared.Length && (int)(shared[i] >> 32) == texel; i++)
            {
                triangles.Add((int)shared[i]);
            }

            if (search.FindIn(texel, CollectionsMarshal.AsSpan(triangles), points, found, firstOnly))
            {
                break;
            }
        }

        return found;
    }

    /// <summary>
    /// Every texel two or more triangles touch, with each triangle that touches it, sorted by texel and within a texel
    /// by triangle. Most texels have one triangle, which can't share with another, so the search never visits them: it
    /// takes each triangle's runs of texels along each row, and only walks where two runs on one row overlap. Each pair
    /// is the texel in the high 32 bits and the triangle in the low ones, so sorting the numbers sorts the pairs.
    /// </summary>
    private long[] SharedTexels() => SortedUnique(OverlapPairs(RowRuns()));

    /// <summary>Each triangle's runs of touched texels along each row, leaving out the triangles the search leaves out.</summary>
    private List<(int Y, int From, int To, int Triangle)> RowRuns()
    {
        var runs = new List<(int Y, int From, int To, int Triangle)>();
        var rows = new List<(int Y, int From, int To)>();
        for (int t = 0; t < stretch.Length; t++)
        {
            if (double.IsNaN(stretch[t]))
            {
                continue;
            }

            UnwrapMath.TouchedRows(xs.AsSpan(t * 3, 3), ys.AsSpan(t * 3, 3), size, rows);
            foreach (var (y, from, to) in CollectionsMarshal.AsSpan(rows))
            {
                runs.Add((y, from, to, t));
            }
        }

        return runs;
    }

    /// <summary>For every texel two runs on one row share, the texel and each run's triangle, as texel-and-triangle numbers.</summary>
    private List<long> OverlapPairs(List<(int Y, int From, int To, int Triangle)> runs)
    {
        // By row, then by where each run starts, so a run can only overlap the ones after it that start before it ends.
        // Each is the texel it starts at in the high 32 bits and the run in the low ones, as numbers sort fastest.
        var all = CollectionsMarshal.AsSpan(runs);
        var order = new long[all.Length];
        for (int i = 0; i < all.Length; i++)
        {
            order[i] = ((long)(all[i].Y * size + all[i].From) << 32) | (uint)i;
        }

        Array.Sort(order);
        var shared = new List<long>();
        for (int i = 0; i < order.Length; i++)
        {
            var a = all[(int)order[i]];
            for (int j = i + 1; j < order.Length; j++)
            {
                var b = all[(int)order[j]];
                if (b.Y != a.Y || b.From > a.To)
                {
                    break;
                }

                for (int x = b.From; x <= Math.Min(a.To, b.To); x++)
                {
                    long texel = (long)(a.Y * size + x) << 32;
                    shared.Add(texel | (uint)a.Triangle);
                    shared.Add(texel | (uint)b.Triangle);
                }
            }
        }

        return shared;
    }

    /// <summary>
    /// The pairs sorted by texel, then by triangle, which is the order the search reports in, each once. A texel three
    /// runs share comes up once for each two of them, so each of its triangles is kept once.
    /// </summary>
    private static long[] SortedUnique(List<long> shared)
    {
        var pairs = shared.ToArray();
        Array.Sort(pairs);
        int kept = 0;
        for (int i = 0; i < pairs.Length; i++)
        {
            if (kept == 0 || pairs[i] != pairs[kept - 1])
            {
                pairs[kept++] = pairs[i];
            }
        }

        return pairs[..kept];
    }

    /// <summary>
    /// Adds the far shares among the triangles touching one texel; whether to stop, having found the first. Fills
    /// <paramref name="points"/> with where on the surface each triangle comes nearest the texel's middle.
    /// </summary>
    private bool FindIn(int texel, ReadOnlySpan<int> triangles, List<Vector3D> points, List<FarShare> found, bool firstOnly)
    {
        int x = texel % size;
        int y = texel / size;
        points.Clear();
        foreach (int triangle in triangles)
        {
            points.Add(SurfacePoint(triangle * 3, x + 0.5, y + 0.5));
        }

        for (int i = 0; i < triangles.Length; i++)
        {
            int a = triangles[i];
            for (int j = i + 1; j < triangles.Length; j++)
            {
                int b = triangles[j];
                if (chartOf[a] != chartOf[b])
                {
                    continue;
                }

                var between = points[i] - points[j];
                double reach = NeighbourReach * Math.Max(stretch[a], stretch[b]);
                if (Vector3D.Dot(between, between) > reach * reach)
                {
                    found.Add(new FarShare(a, b, x, y, between.Length()));
                    if (firstOnly)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>
    /// How many metres one texel covers along the triangle's most stretched direction: the largest singular value of
    /// the map from its UVs, in texels, to its corners. NaN when it has no area in the UVs.
    /// </summary>
    private double Stretch(int at)
    {
        double e1x = xs[at + 1] - xs[at];
        double e1y = ys[at + 1] - ys[at];
        double e2x = xs[at + 2] - xs[at];
        double e2y = ys[at + 2] - ys[at];
        double det = e1x * e2y - e2x * e1y;
        if (Math.Abs(det) <= 1e-9)
        {
            return double.NaN;
        }

        var p0 = positions[at];
        var p1 = positions[at + 1] - p0;
        var p2 = positions[at + 2] - p0;

        // The map's columns: how far the surface moves per texel along u and along v.
        var ju = new Vector3D(p1.X * e2y - p2.X * e1y, p1.Y * e2y - p2.Y * e1y, p1.Z * e2y - p2.Z * e1y) / det;
        var jv = new Vector3D(p2.X * e1x - p1.X * e2x, p2.Y * e1x - p1.Y * e2x, p2.Z * e1x - p1.Z * e2x) / det;
        double uu = Vector3D.Dot(ju, ju);
        double uv = Vector3D.Dot(ju, jv);
        double vv = Vector3D.Dot(jv, jv);
        double half = (uu + vv) * 0.5;
        double largest = half + Math.Sqrt(Math.Max(0.0, half * half - (uu * vv - uv * uv)));
        return Math.Sqrt(largest);
    }

    /// <summary>The point on the surface where the triangle comes nearest, in its UVs, to (px, py).</summary>
    private Vector3D SurfacePoint(int at, double px, double py)
    {
        double ax = xs[at];
        double ay = ys[at];
        double e1x = xs[at + 1] - ax;
        double e1y = ys[at + 1] - ay;
        double e2x = xs[at + 2] - ax;
        double e2y = ys[at + 2] - ay;
        double det = e1x * e2y - e2x * e1y;
        double qx = px - ax;
        double qy = py - ay;
        double s = (qx * e2y - e2x * qy) / det;
        double t = (e1x * qy - qx * e1y) / det;

        var (w0, w1, w2) = s >= 0.0 && t >= 0.0 && s + t <= 1.0 ? (1.0 - s - t, s, t) : NearestOnEdges(at, px, py);
        return positions[at] * w0 + positions[at + 1] * w1 + positions[at + 2] * w2;
    }

    /// <summary>
    /// For a point outside the triangle in its UVs, the weights of its corners at the nearest point on its nearest
    /// edge.
    /// </summary>
    private (double W0, double W1, double W2) NearestOnEdges(int at, double px, double py)
    {
        double best = double.MaxValue;
        var weights = (1.0, 0.0, 0.0);
        for (int e = 0; e < 3; e++)
        {
            int i = e;
            int j = (e + 1) % 3;
            double dx = xs[at + j] - xs[at + i];
            double dy = ys[at + j] - ys[at + i];
            double lengthSquared = dx * dx + dy * dy;
            double along = lengthSquared > 0.0
                ? Math.Clamp(((px - xs[at + i]) * dx + (py - ys[at + i]) * dy) / lengthSquared, 0.0, 1.0)
                : 0.0;
            double nx = xs[at + i] + dx * along - px;
            double ny = ys[at + i] + dy * along - py;
            double distance = nx * nx + ny * ny;
            if (distance < best)
            {
                best = distance;
                weights = e switch
                {
                    0 => (1.0 - along, along, 0.0),
                    1 => (0.0, 1.0 - along, along),
                    _ => (along, 0.0, 1.0 - along),
                };
            }
        }

        return weights;
    }
}
