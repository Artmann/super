using System.Numerics;
using System.Runtime.Intrinsics;

namespace Super.Cook.Models;

/// <summary>A triangle as rays are tested against it: one corner, the two edges from it, and its normal by its winding.</summary>
internal readonly struct BvhTriangle(Vector3 a, Vector3 b, Vector3 c)
{
    public readonly Vector3 A = a;
    public readonly Vector3 Edge1 = b - a;
    public readonly Vector3 Edge2 = c - a;
    public readonly Vector3 Normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
}

/// <summary>
/// A box in the tree. A leaf holds <see cref="Count"/> triangles from <see cref="First"/> on. An inner node has Count 0
/// and its children at First and First + 1.
/// </summary>
internal struct BvhNode
{
    public Vector3 Min;
    public Vector3 Max;
    public int First;
    public int Count;
}

/// <summary>
/// A bounding volume hierarchy over triangles, so a ray finds what it hits without testing every one. Built once, then
/// safe to query from many threads. Triangles count from either side.
/// </summary>
public sealed class Bvh
{
    /// <summary>How deep a walk's stack goes. The builder keeps the tree shallower than this.</summary>
    internal const int StackSize = 128;

    private readonly BvhTriangle[] _triangles;
    private readonly BvhNode[] _tree;

    /// <summary>Builds the hierarchy over the triangles <paramref name="indices"/> names, three corners each.</summary>
    public Bvh(ReadOnlySpan<Vector3> positions, ReadOnlySpan<int> indices)
    {
        var triangles = new List<BvhTriangle>(indices.Length / 3);
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            var a = positions[indices[i]];
            var b = positions[indices[i + 1]];
            var c = positions[indices[i + 2]];
            // A triangle with no area can't be hit, and has no normal.
            if (Vector3.Cross(b - a, c - a).LengthSquared() > 1e-20f)
            {
                triangles.Add(new BvhTriangle(a, b, c));
            }
        }

        var builder = new BvhBuilder(triangles);
        var order = builder.Order;
        _triangles = new BvhTriangle[order.Length];
        for (int i = 0; i < order.Length; i++)
        {
            _triangles[i] = triangles[order[i]];
        }

        _tree = builder.Nodes.ToArray();
    }

    /// <summary>How many triangles it holds, leaving out those with no area.</summary>
    public int Count => _triangles.Length;

    /// <summary>Whether the ray hits anything closer than <paramref name="maxDistance"/>. <paramref name="direction"/> must be unit length.</summary>
    public bool Any(Vector3 origin, Vector3 direction, float maxDistance) =>
        Trace(origin, direction, maxDistance, anyHit: true, out _) >= 0;

    /// <summary>
    /// Which of eight rays from one point hit anything before their distance runs out, as a bit each. Each ray gets the
    /// answer <see cref="Any"/> gives it, in an eighth of the walks when the rays point about the same way.
    /// </summary>
    internal int AnyOfEight(in BvhPackets.Rays rays)
    {
        if (_triangles.Length == 0)
        {
            return 0;
        }

        int blocked = BvhPackets.Blocked(_tree, _triangles, rays);

        // A ray along an axis divides by zero in the boxes' test, so it's walked on its own.
        for (int lane = 0; lane < Vector256<float>.Count; lane++)
        {
            if ((rays.Alone >> lane & 1) != 0 && Any(rays.Origin, rays.Direction(lane), rays.MaxDistance[0]))
            {
                blocked |= 1 << lane;
            }
        }

        return blocked;
    }

    /// <summary>
    /// The nearest hit closer than <paramref name="maxDistance"/>: how far along the ray it is and the normal of the
    /// triangle it hits, by its winding. <paramref name="direction"/> must be unit length.
    /// </summary>
    public bool Closest(Vector3 origin, Vector3 direction, float maxDistance, out float distance, out Vector3 normal)
    {
        int found = Trace(origin, direction, maxDistance, anyHit: false, out distance);
        normal = found >= 0 ? _triangles[found].Normal : default;
        return found >= 0;
    }

    /// <summary>
    /// The nearest hit of each of eight rays among <paramref name="among"/>, triangles <see cref="Touching"/> found: how
    /// far along the ray, and which triangle, or -1 for none. Each ray gets the answer <c>Closest</c> gives a ray that
    /// stays inside the box they were found with, without walking the tree.
    /// </summary>
    internal void ClosestOfEight(ReadOnlySpan<int> among, in BvhPackets.Rays rays, out Vector256<float> distances, out Vector256<int> found) =>
        BvhPackets.Closest(_triangles, among, rays, out distances, out found);

    /// <summary>The normal of a triangle <see cref="Touching"/> found, by its winding.</summary>
    internal Vector3 NormalOf(int triangle) => _triangles[triangle].Normal;

    /// <summary>
    /// Finds the triangles whose bounds touch the box from <paramref name="min"/> to <paramref name="max"/>, for
    /// <see cref="ClosestOfEight"/>. Returns how many it put in <paramref name="found"/>, or -1 when there are more
    /// than fit.
    /// </summary>
    public int Touching(Vector3 min, Vector3 max, Span<int> found) => new BvhRegion(min, max).Gather(_tree, _triangles, found);

    /// <summary>A ray as the boxes are tested against it.</summary>
    private readonly struct Ray(Vector3 origin, Vector3 direction)
    {
        public readonly Vector3 Origin = origin;
        public readonly Vector3 Direction = direction;
        public readonly Vector3 Inverse = new(1f / direction.X, 1f / direction.Y, 1f / direction.Z);
    }

    /// <summary>The triangle the ray hits nearest, or with <paramref name="anyHit"/> any it hits, or -1 for none.</summary>
    private int Trace(Vector3 origin, Vector3 direction, float maxDistance, bool anyHit, out float distance)
    {
        distance = maxDistance;
        var ray = new Ray(origin, direction);
        if (_triangles.Length == 0 || !Enters(_tree[0], ray, distance, out _))
        {
            return -1;
        }

        // Each box waiting to be looked in, with how far along the ray goes into it.
        int last = -1;
        Span<(int Node, float At)> stack = stackalloc (int, float)[StackSize];
        int top = 0;
        stack[top++] = (0, 0f);
        while (top > 0)
        {
            var (index, at) = stack[--top];
            // A hit found since may be nearer than the box.
            if (at > distance)
            {
                continue;
            }

            ref readonly var node = ref _tree[index];
            if (node.Count == 0)
            {
                top = PushEntered(node.First, ray, distance, stack, top);
                continue;
            }

            int found = HitInLeaf(node, origin, direction, ref distance, anyHit);
            last = found >= 0 ? found : last;
            if (anyHit && found >= 0)
            {
                return found;
            }
        }

        return last;
    }

    /// <summary>
    /// Puts those of the two children from <paramref name="first"/> the ray enters on the stack, the one it enters
    /// first on top, so the nearest hit is found early and the boxes behind it are passed by. Returns the stack's new top.
    /// </summary>
    private int PushEntered(int first, in Ray ray, float distance, Span<(int Node, float At)> stack, int top)
    {
        bool left = Enters(_tree[first], ray, distance, out float leftAt);
        bool right = Enters(_tree[first + 1], ray, distance, out float rightAt);
        bool leftFirst = !(rightAt < leftAt);
        if (leftFirst ? right : left)
        {
            stack[top++] = leftFirst ? (first + 1, rightAt) : (first, leftAt);
        }

        if (leftFirst ? left : right)
        {
            stack[top++] = leftFirst ? (first, leftAt) : (first + 1, rightAt);
        }

        return top;
    }

    /// <summary>
    /// The last of a leaf's triangles the ray hits closer than <paramref name="distance"/>, which moves in to each hit,
    /// or -1 when it hits none. With <paramref name="anyHit"/>, the first it hits.
    /// </summary>
    private int HitInLeaf(in BvhNode node, Vector3 origin, Vector3 direction, ref float distance, bool anyHit)
    {
        int found = -1;
        for (int i = node.First; i < node.First + node.Count; i++)
        {
            if (Intersect(_triangles[i], origin, direction, distance, out float t))
            {
                distance = t;
                found = i;
                if (anyHit)
                {
                    return found;
                }
            }
        }

        return found;
    }

    // Möller and Trumbore's test, from either side.
    private static bool Intersect(in BvhTriangle triangle, Vector3 origin, Vector3 direction, float maxDistance, out float distance)
    {
        distance = 0f;
        var p = Vector3.Cross(direction, triangle.Edge2);
        float determinant = Vector3.Dot(triangle.Edge1, p);
        if (MathF.Abs(determinant) < 1e-12f)
        {
            return false;
        }

        float inverse = 1f / determinant;
        var s = origin - triangle.A;
        float u = Vector3.Dot(s, p) * inverse;
        if (u < 0f || u > 1f)
        {
            return false;
        }

        var q = Vector3.Cross(s, triangle.Edge1);
        float v = Vector3.Dot(direction, q) * inverse;
        if (v < 0f || u + v > 1f)
        {
            return false;
        }

        distance = Vector3.Dot(triangle.Edge2, q) * inverse;
        return distance > 1e-6f && distance < maxDistance;
    }

    // The slab test: whether the ray passes through the box before maxDistance, and how far along it goes in.
    private static bool Enters(in BvhNode box, in Ray ray, float maxDistance, out float enter)
    {
        var t0 = (box.Min - ray.Origin) * ray.Inverse;
        var t1 = (box.Max - ray.Origin) * ray.Inverse;
        var near = Vector3.Min(t0, t1);
        var far = Vector3.Max(t0, t1);
        enter = MathF.Max(MathF.Max(near.X, near.Y), MathF.Max(near.Z, 0f));
        float exit = MathF.Min(MathF.Min(far.X, far.Y), MathF.Min(far.Z, maxDistance));
        // A ray along a box's face gives NaN, which counts as entering: a wasted look inside, never a missed hit.
        return !(enter > exit);
    }
}
