using System.Numerics;
using System.Runtime.Intrinsics;

namespace Super.Cook.Models;

/// <summary>
/// Walks a <see cref="Bvh"/> with eight rays from one point at once, a ray in each lane of a vector. Every lane does
/// the sums <see cref="Bvh.Any"/> does in the same order, so each ray gets the same answer as on its own.
/// </summary>
internal static class BvhPackets
{
    private const int All = 0xFF;

    /// <summary>Eight rays from one point, as the boxes and triangles are tested against them.</summary>
    public readonly struct Rays
    {
        public readonly Vector3 Origin;
        public readonly Vector256<float> X;
        public readonly Vector256<float> Y;
        public readonly Vector256<float> Z;
        public readonly Vector256<float> InverseX;
        public readonly Vector256<float> InverseY;
        public readonly Vector256<float> InverseZ;
        public readonly Vector256<float> MaxDistance;

        /// <summary>
        /// The rays that can't be walked here, a bit each: one along an axis has no finite inverse, and the boxes' test
        /// would make a number of nothing times infinity.
        /// </summary>
        public readonly int Alone;

        public Rays(Vector3 origin, Vector256<float> x, Vector256<float> y, Vector256<float> z, float maxDistance)
        {
            Origin = origin;
            (X, Y, Z) = (x, y, z);
            InverseX = Vector256<float>.One / x;
            InverseY = Vector256<float>.One / y;
            InverseZ = Vector256<float>.One / z;
            MaxDistance = Vector256.Create(maxDistance);
            var infinity = Vector256.Create(float.PositiveInfinity);
            var finite = Vector256.LessThan(Vector256.Abs(InverseX), infinity)
                & Vector256.LessThan(Vector256.Abs(InverseY), infinity)
                & Vector256.LessThan(Vector256.Abs(InverseZ), infinity);
            Alone = All & ~(int)finite.ExtractMostSignificantBits();
        }

        /// <summary>The way one of the rays points.</summary>
        public Vector3 Direction(int lane) => new(X[lane], Y[lane], Z[lane]);
    }

    /// <summary>Which of the rays hit a triangle before their distance runs out, a bit each. Rays that are <see cref="Rays.Alone"/> never do.</summary>
    public static int Blocked(ReadOnlySpan<BvhNode> tree, ReadOnlySpan<BvhTriangle> triangles, in Rays rays)
    {
        int open = All & ~rays.Alone;
        int all = open;

        // Each box waiting to be looked in, with the rays that enter it.
        Span<(int Node, int Rays)> stack = stackalloc (int, int)[Bvh.StackSize];
        int top = 0;
        stack[top++] = (0, Entering(tree[0], rays) & open);
        while (top > 0 && open != 0)
        {
            var (index, entering) = stack[--top];
            // Rays blocked since have nothing left to find.
            entering &= open;
            if (entering == 0)
            {
                continue;
            }

            ref readonly var node = ref tree[index];
            if (node.Count > 0)
            {
                // Only the rays that enter the leaf's box, so a ray's answer never depends on which rays it travels with.
                open &= ~(HitsInLeaf(triangles.Slice(node.First, node.Count), rays) & entering);
                continue;
            }

            stack[top++] = (node.First + 1, Entering(tree[node.First + 1], rays) & entering);
            stack[top++] = (node.First, Entering(tree[node.First], rays) & entering);
        }

        return all & ~open;
    }

    /// <summary>The rays that pass through the box before their distance runs out, a bit each.</summary>
    private static int Entering(in BvhNode box, in Rays rays)
    {
        var low = box.Min - rays.Origin;
        var high = box.Max - rays.Origin;
        var x0 = Vector256.Create(low.X) * rays.InverseX;
        var x1 = Vector256.Create(high.X) * rays.InverseX;
        var y0 = Vector256.Create(low.Y) * rays.InverseY;
        var y1 = Vector256.Create(high.Y) * rays.InverseY;
        var z0 = Vector256.Create(low.Z) * rays.InverseZ;
        var z1 = Vector256.Create(high.Z) * rays.InverseZ;

        // No ray here has a zero in its direction, so none of these is NaN, and the quick minimum and maximum, which
        // differ between processors only for NaN, give every processor the same answer.
        var enter = Vector256.MaxNative(
            Vector256.MaxNative(Vector256.MinNative(x0, x1), Vector256.MinNative(y0, y1)),
            Vector256.MaxNative(Vector256.MinNative(z0, z1), Vector256<float>.Zero));
        var exit = Vector256.MinNative(
            Vector256.MinNative(Vector256.MaxNative(x0, x1), Vector256.MaxNative(y0, y1)),
            Vector256.MinNative(Vector256.MaxNative(z0, z1), rays.MaxDistance));
        return All & ~(int)Vector256.GreaterThan(enter, exit).ExtractMostSignificantBits();
    }

    /// <summary>The rays that hit one of a leaf's triangles, a bit each.</summary>
    private static int HitsInLeaf(ReadOnlySpan<BvhTriangle> leaf, in Rays rays)
    {
        int hits = 0;
        foreach (ref readonly var triangle in leaf)
        {
            hits |= Hits(triangle, rays);
        }

        return hits;
    }

    /// <summary>
    /// The nearest of <paramref name="among"/> each ray hits before its distance runs out: how far along the ray, and
    /// which triangle, or -1 for none. Of two hits equally far, the one named first is kept, as <see cref="Bvh.Closest"/>
    /// keeps the one it meets first.
    /// </summary>
    public static void Closest(
        ReadOnlySpan<BvhTriangle> triangles, ReadOnlySpan<int> among, in Rays rays, out Vector256<float> distance, out Vector256<int> found)
    {
        distance = rays.MaxDistance;
        found = Vector256.Create(-1);
        foreach (int index in among)
        {
            var nearer = Reached(triangles[index], rays, distance, out var at);
            distance = Vector256.ConditionalSelect(nearer, at, distance);
            found = Vector256.ConditionalSelect(nearer.AsInt32(), Vector256.Create(index), found);
        }
    }

    private static int Hits(in BvhTriangle triangle, in Rays rays) =>
        (int)Reached(triangle, rays, rays.MaxDistance, out _).ExtractMostSignificantBits();

    // Möller and Trumbore's test, from either side, for eight rays: the lanes of the rays that hit the triangle closer
    // than within, and how far along each ray. The rays share a point, so what depends on it alone is worked out once.
    private static Vector256<float> Reached(in BvhTriangle triangle, in Rays rays, Vector256<float> within, out Vector256<float> distance)
    {
        var (edge1, edge2) = (triangle.Edge1, triangle.Edge2);
        var s = rays.Origin - triangle.A;
        var q = Vector3.Cross(s, edge1);
        float along = Vector3.Dot(edge2, q);

        // p is the ray's direction crossed with the second edge.
        var px = rays.Y * edge2.Z - rays.Z * edge2.Y;
        var py = rays.Z * edge2.X - rays.X * edge2.Z;
        var pz = rays.X * edge2.Y - rays.Y * edge2.X;
        var determinant = Dot(px, py, pz, edge1);
        var inverse = Vector256<float>.One / determinant;
        var u = Dot(px, py, pz, s) * inverse;
        var v = Dot(rays.X, rays.Y, rays.Z, q) * inverse;
        distance = Vector256.Create(along) * inverse;

        var misses = Vector256.LessThan(Vector256.Abs(determinant), Vector256.Create(1e-12f))
            | Vector256.LessThan(u, Vector256<float>.Zero)
            | Vector256.GreaterThan(u, Vector256<float>.One)
            | Vector256.LessThan(v, Vector256<float>.Zero)
            | Vector256.GreaterThan(u + v, Vector256<float>.One);
        var reaches = Vector256.GreaterThan(distance, Vector256.Create(1e-6f)) & Vector256.LessThan(distance, within);
        return Vector256.AndNot(reaches, misses);
    }

    /// <summary>Eight vectors' dot products with one, summed in the order <see cref="Vector3.Dot"/> sums them.</summary>
    private static Vector256<float> Dot(Vector256<float> x, Vector256<float> y, Vector256<float> z, Vector3 with) =>
        x * with.X + y * with.Y + z * with.Z;
}
