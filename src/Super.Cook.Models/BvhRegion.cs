using System.Numerics;

namespace Super.Cook.Models;

/// <summary>
/// A box a <see cref="Bvh"/>'s triangles are gathered from, so rays that stay in it are tested against those alone.
/// Triangles are judged by their bounds, so some that only come near are gathered too, and none that reaches in is
/// left out.
/// </summary>
internal readonly struct BvhRegion(Vector3 min, Vector3 max)
{
    /// <summary>
    /// Puts the triangles that reach into the box in <paramref name="found"/>, by their place in
    /// <paramref name="triangles"/>. Returns how many, or -1 when there are more than fit.
    /// </summary>
    public int Gather(ReadOnlySpan<BvhNode> tree, ReadOnlySpan<BvhTriangle> triangles, Span<int> found)
    {
        if (triangles.Length == 0)
        {
            return 0;
        }

        int count = 0;
        Span<int> stack = stackalloc int[Bvh.StackSize];
        int top = 0;
        stack[top++] = 0;
        while (top > 0 && count >= 0)
        {
            ref readonly var node = ref tree[stack[--top]];
            if (!Touches(node.Min, node.Max))
            {
                continue;
            }

            if (node.Count == 0)
            {
                stack[top++] = node.First + 1;
                stack[top++] = node.First;
                continue;
            }

            count = AddFrom(node, triangles, found, count);
        }

        return count;
    }

    /// <summary>Adds a leaf's triangles that reach into the box, and returns the new count, or -1 when they don't fit.</summary>
    private int AddFrom(in BvhNode leaf, ReadOnlySpan<BvhTriangle> triangles, Span<int> found, int count)
    {
        for (int i = leaf.First; i < leaf.First + leaf.Count; i++)
        {
            ref readonly var triangle = ref triangles[i];
            var b = triangle.A + triangle.Edge1;
            var c = triangle.A + triangle.Edge2;
            if (!Touches(Vector3.Min(triangle.A, Vector3.Min(b, c)), Vector3.Max(triangle.A, Vector3.Max(b, c))))
            {
                continue;
            }

            if (count == found.Length)
            {
                return -1;
            }

            found[count++] = i;
        }

        return count;
    }

    private bool Touches(Vector3 low, Vector3 high) =>
        low.X <= max.X && high.X >= min.X
        && low.Y <= max.Y && high.Y >= min.Y
        && low.Z <= max.Z && high.Z >= min.Z;
}
