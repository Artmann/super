using System.Numerics;

namespace Super.Cook.Models;

/// <summary>
/// Builds a <see cref="Bvh"/>'s nodes over the triangles, and the order the leaves hold them in. Each box is split
/// where the two halves' surfaces times their triangle counts add up to least, which is what a ray's walk costs, so
/// rays pass by most of the mesh. The same triangles always give the same tree.
/// </summary>
internal sealed class BvhBuilder
{
    private const int LeafSize = 4;

    /// <summary>How many slices each side of a box is cut into to look for the best split.</summary>
    private const int Bins = 16;

    /// <summary>
    /// How deep the best split is looked for. Deeper, boxes are cut in half by count, which ends within 32 more levels,
    /// so a walk's stack of <see cref="Bvh.StackSize"/> always holds.
    /// </summary>
    private const int DeepestChosenSplit = 48;

    private readonly Vector3[] _mins;
    private readonly Vector3[] _maxs;
    private readonly Vector3[] _centres;
    private readonly float[] _keys;

    public BvhBuilder(List<BvhTriangle> triangles)
    {
        int count = triangles.Count;
        Order = new int[count];
        _mins = new Vector3[count];
        _maxs = new Vector3[count];
        _centres = new Vector3[count];
        _keys = new float[count];
        for (int i = 0; i < count; i++)
        {
            Order[i] = i;
            var t = triangles[i];
            var b = t.A + t.Edge1;
            var c = t.A + t.Edge2;
            _mins[i] = Vector3.Min(t.A, Vector3.Min(b, c));
            _maxs[i] = Vector3.Max(t.A, Vector3.Max(b, c));
            _centres[i] = t.A + (t.Edge1 + t.Edge2) / 3f;
        }

        Nodes.Add(default);
        if (count > 0)
        {
            Split(0, new Run(0, count), 0);
        }
    }

    /// <summary>The triangles in the order the leaves hold them, by their index in the list given.</summary>
    public int[] Order { get; }

    public List<BvhNode> Nodes { get; } = [];

    /// <summary>A run of <see cref="Order"/>.</summary>
    private readonly record struct Run(int First, int Count);

    private readonly record struct Box(Vector3 Min, Vector3 Max)
    {
        public static readonly Box Empty = new(new Vector3(float.MaxValue), new Vector3(float.MinValue));

        public Box With(Vector3 min, Vector3 max) => new(Vector3.Min(Min, min), Vector3.Max(Max, max));

        /// <summary>Half the box's surface, which is what its share of rays goes by.</summary>
        public float Surface()
        {
            var size = Max - Min;
            return size.X * size.Y + size.Y * size.Z + size.Z * size.X;
        }
    }

    private void Split(int index, Run run, int depth)
    {
        var (bounds, centres) = Bounds(run);
        if (run.Count <= LeafSize)
        {
            Nodes[index] = new BvhNode { Min = bounds.Min, Max = bounds.Max, First = run.First, Count = run.Count };
            return;
        }

        int half = depth < DeepestChosenSplit ? SplitBySurface(run, centres) : 0;
        if (half == 0)
        {
            half = SplitInHalf(run, centres);
        }

        int children = Nodes.Count;
        Nodes.Add(default);
        Nodes.Add(default);
        Nodes[index] = new BvhNode { Min = bounds.Min, Max = bounds.Max, First = children, Count = 0 };
        Split(children, new Run(run.First, half), depth + 1);
        Split(children + 1, new Run(run.First + half, run.Count - half), depth + 1);
    }

    /// <summary>Sorts the range along the centres' longest side and returns half its count: the split that always works.</summary>
    private int SplitInHalf(Run run, Box centres)
    {
        int axis = LongestAxis(centres);
        for (int i = run.First; i < run.First + run.Count; i++)
        {
            _keys[i] = _centres[Order[i]][axis];
        }

        Array.Sort(_keys, Order, run.First, run.Count);
        return run.Count / 2;
    }

    private static int LongestAxis(Box box)
    {
        var extent = box.Max - box.Min;
        return extent.X >= extent.Y && extent.X >= extent.Z ? 0 : extent.Y >= extent.Z ? 1 : 2;
    }

    /// <summary>
    /// Moves the range's triangles to either side of the cheapest cut found, and returns how many are on the first
    /// side. Returns 0 when no cut parts them, as when their centres are all in one place.
    /// </summary>
    private int SplitBySurface(Run run, Box centres)
    {
        float best = float.MaxValue;
        int bestAxis = -1;
        int bestBin = 0;
        Span<Box> boxes = stackalloc Box[Bins];
        Span<int> counts = stackalloc int[Bins];
        for (int axis = 0; axis < 3; axis++)
        {
            float low = centres.Min[axis];
            float scale = Bins / (centres.Max[axis] - low);
            if (!float.IsFinite(scale))
            {
                continue;
            }

            Fill(run, new Slices(axis, low, scale), boxes, counts);
            var (cost, bin) = CheapestCut(boxes, counts);
            if (cost < best)
            {
                (best, bestAxis, bestBin) = (cost, axis, bin);
            }
        }

        if (bestAxis < 0)
        {
            return 0;
        }

        float from = centres.Min[bestAxis];
        return Partition(run, bestAxis, from, Bins / (centres.Max[bestAxis] - from), bestBin);
    }

    /// <summary>How a box is sliced along an axis: where the first slice starts and how many slices a metre holds.</summary>
    private readonly record struct Slices(int Axis, float Low, float Scale);

    private static int BinOf(float centre, float low, float scale) =>
        Math.Clamp((int)((centre - low) * scale), 0, Bins - 1);

    /// <summary>Sorts the range's triangles into slices along an axis: each slice's bounds and how many it holds.</summary>
    private void Fill(Run run, Slices slices, Span<Box> boxes, Span<int> counts)
    {
        var (axis, low, scale) = slices;
        boxes.Fill(Box.Empty);
        counts.Clear();
        for (int i = run.First; i < run.First + run.Count; i++)
        {
            int triangle = Order[i];
            int bin = BinOf(_centres[triangle][axis], low, scale);
            boxes[bin] = boxes[bin].With(_mins[triangle], _maxs[triangle]);
            counts[bin]++;
        }
    }

    /// <summary>
    /// The cheapest place to cut between slices, as the slice the second side starts at, and what it costs. The cost is
    /// float.MaxValue when every triangle is in one slice.
    /// </summary>
    private static (float Cost, int Bin) CheapestCut(ReadOnlySpan<Box> boxes, ReadOnlySpan<int> counts)
    {
        // What the slices from each one to the last cost together.
        Span<float> after = stackalloc float[Bins];
        var box = Box.Empty;
        int count = 0;
        for (int bin = Bins - 1; bin > 0; bin--)
        {
            count += counts[bin];
            box = counts[bin] > 0 ? box.With(boxes[bin].Min, boxes[bin].Max) : box;
            after[bin] = count > 0 ? box.Surface() * count : float.MaxValue;
        }

        float best = float.MaxValue;
        int bestBin = 0;
        box = Box.Empty;
        count = 0;
        for (int bin = 1; bin < Bins; bin++)
        {
            count += counts[bin - 1];
            box = counts[bin - 1] > 0 ? box.With(boxes[bin - 1].Min, boxes[bin - 1].Max) : box;
            if (count == 0 || after[bin] == float.MaxValue)
            {
                continue;
            }

            float cost = box.Surface() * count + after[bin];
            if (cost < best)
            {
                (best, bestBin) = (cost, bin);
            }
        }

        return (best, bestBin);
    }

    /// <summary>Moves the triangles in slices before <paramref name="bin"/> to the front of the range, and returns how many there are.</summary>
    private int Partition(Run run, int axis, float low, float scale, int bin)
    {
        int left = run.First;
        int right = run.First + run.Count - 1;
        while (left <= right)
        {
            if (BinOf(_centres[Order[left]][axis], low, scale) < bin)
            {
                left++;
            }
            else
            {
                (Order[left], Order[right]) = (Order[right], Order[left]);
                right--;
            }
        }

        return left - run.First;
    }

    /// <summary>The box round the range's triangles, and the box round their centres.</summary>
    private (Box Bounds, Box Centres) Bounds(Run run)
    {
        var bounds = Box.Empty;
        var centres = Box.Empty;
        for (int i = run.First; i < run.First + run.Count; i++)
        {
            int triangle = Order[i];
            bounds = bounds.With(_mins[triangle], _maxs[triangle]);
            centres = centres.With(_centres[triangle], _centres[triangle]);
        }

        return (bounds, centres);
    }
}
