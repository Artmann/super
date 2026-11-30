using System.Numerics;

namespace Rendition;

/// <summary>Small sums and tests the lightmap unwrap and its check share.</summary>
internal static class UnwrapMath
{
    /// <summary>The same position with any -0 made 0, so they weld.</summary>
    public static Vector3 Clean(Vector3 p) => new(p.X + 0f, p.Y + 0f, p.Z + 0f);

    public static double Min(ReadOnlySpan<double> values)
    {
        double min = double.MaxValue;
        foreach (double value in values)
        {
            min = Math.Min(min, value);
        }

        return min;
    }

    public static double Max(ReadOnlySpan<double> values)
    {
        double max = double.MinValue;
        foreach (double value in values)
        {
            max = Math.Max(max, value);
        }

        return max;
    }

    /// <summary>The smallest of the three values from <paramref name="at"/>, one triangle's corners.</summary>
    public static double Min3(double[] values, int at) => Math.Min(values[at], Math.Min(values[at + 1], values[at + 2]));

    /// <summary>The largest of the three values from <paramref name="at"/>, one triangle's corners.</summary>
    public static double Max3(double[] values, int at) => Math.Max(values[at], Math.Max(values[at + 1], values[at + 2]));

    /// <summary>The signed area of the triangle whose three corners start at <paramref name="at"/>.</summary>
    public static double SignedArea(double[] xs, double[] ys, int at) =>
        ((xs[at + 1] - xs[at]) * (ys[at + 2] - ys[at]) - (xs[at + 2] - xs[at]) * (ys[at + 1] - ys[at])) * 0.5;

    /// <summary>
    /// Sorts items into buckets, keeping their order within each: bucket b holds <c>Items[Start[b]]</c> up to
    /// <c>Items[Start[b + 1]]</c>.
    /// </summary>
    public static (int[] Start, int[] Items) Bucket(List<(int Bucket, int Item)> entries, int bucketCount)
    {
        var start = new int[bucketCount + 1];
        foreach (var (bucket, _) in entries)
        {
            start[bucket + 1]++;
        }

        for (int i = 1; i < start.Length; i++)
        {
            start[i] += start[i - 1];
        }

        var fill = (int[])start.Clone();
        var items = new int[entries.Count];
        foreach (var (bucket, item) in entries)
        {
            items[fill[bucket]++] = item;
        }

        return (start, items);
    }

    /// <summary>
    /// Fills <paramref name="rows"/> with every texel the triangle touches on a page <paramref name="size"/> texels
    /// square, edges and corners included, row by row: one run from one x to another, both included, per row. A
    /// triangle cut to one row of texels is still convex, so the texels it touches there are side by side, from the
    /// texel its leftmost point there is in to the one its rightmost point is in. Those points come from where the
    /// edges cross the row. When one lies on or very near a texel line, rounding could put it on either side, so that
    /// end is settled texel by texel with the exact test instead.
    /// </summary>
    public static void TouchedRows(ReadOnlySpan<double> xs, ReadOnlySpan<double> ys, int size, List<(int Y, int From, int To)> rows)
    {
        rows.Clear();
        int x0 = Math.Clamp((int)Math.Floor(Min(xs)), 0, size - 1);
        int x1 = Math.Clamp((int)Math.Floor(Max(xs)), 0, size - 1);
        int y0 = Math.Clamp((int)Math.Floor(Min(ys)), 0, size - 1);
        int y1 = Math.Clamp((int)Math.Floor(Max(ys)), 0, size - 1);
        for (int y = y0; y <= y1; y++)
        {
            var (left, right) = RowReach(xs, ys, y, y + 1.0);
            var run = OffLine(left) && OffLine(right) ? ReachedRun(left, right, x0, x1) : ExactRun(xs, ys, y, (left, right), (x0, x1));
            if (run is var (from, to))
            {
                rows.Add((y, from, to));
            }
        }
    }

    /// <summary>The texels from the one <paramref name="left"/> is in to the one <paramref name="right"/> is in, kept to x0..x1, or null when none of them are.</summary>
    private static (int From, int To)? ReachedRun(double left, double right, int x0, int x1)
    {
        if (Math.Floor(right) < x0 || Math.Floor(left) > x1)
        {
            return null;
        }

        return (Math.Max((int)Math.Floor(left), x0), Math.Min((int)Math.Floor(right), x1));
    }

    /// <summary>
    /// The texels the triangle touches on row <paramref name="y"/>, kept to x0..x1, starting from where the edges reach
    /// and settling each end texel by texel with the exact test; or null when it touches none.
    /// </summary>
    private static (int From, int To)? ExactRun(ReadOnlySpan<double> xs, ReadOnlySpan<double> ys, int y, (double Left, double Right) reach, (int Low, int High) range)
    {
        int from = FirstTouched(xs, ys, y, Math.Clamp((int)Math.Floor(reach.Left), range.Low, range.High), range);
        if (from > range.High)
        {
            return null;
        }

        int to = LastTouched(xs, ys, y, Math.Max(Math.Clamp((int)Math.Floor(reach.Right), range.Low, range.High), from), (from, range.High));
        return from <= to ? (from, to) : null;
    }

    /// <summary>From <paramref name="from"/>, the leftmost texel in the range the triangle touches on row y, or past the range's end when none.</summary>
    private static int FirstTouched(ReadOnlySpan<double> xs, ReadOnlySpan<double> ys, int y, int from, (int Low, int High) range)
    {
        while (from > range.Low && TouchesTexel(xs, ys, from - 1, y))
        {
            from--;
        }

        while (from <= range.High && !TouchesTexel(xs, ys, from, y))
        {
            from++;
        }

        return from;
    }

    /// <summary>From <paramref name="to"/>, the rightmost texel in the range the triangle touches on row y, or before the range's start when none.</summary>
    private static int LastTouched(ReadOnlySpan<double> xs, ReadOnlySpan<double> ys, int y, int to, (int Low, int High) range)
    {
        while (to < range.High && TouchesTexel(xs, ys, to + 1, y))
        {
            to++;
        }

        while (to >= range.Low && !TouchesTexel(xs, ys, to, y))
        {
            to--;
        }

        return to;
    }

    /// <summary>Whether an x is far enough from every texel line that rounding can't move it across one.</summary>
    private static bool OffLine(double x) => Math.Abs(x - Math.Round(x)) > 1e-6;

    /// <summary>
    /// The smallest and largest x of the triangle between <paramref name="top"/> and <paramref name="bottom"/>, from
    /// its edges cut to that band, or NaN for both when no edge reaches the band, which the exact test then settles.
    /// </summary>
    private static (double Left, double Right) RowReach(ReadOnlySpan<double> xs, ReadOnlySpan<double> ys, double top, double bottom)
    {
        double left = double.MaxValue;
        double right = double.MinValue;
        for (int e = 0; e < 3; e++)
        {
            double ax = xs[e];
            double ay = ys[e];
            double bx = xs[(e + 1) % 3];
            double by = ys[(e + 1) % 3];
            if (Math.Max(ay, by) < top || Math.Min(ay, by) > bottom)
            {
                continue;
            }

            double dy = by - ay;
            double from = dy == 0.0 ? ax : ax + (bx - ax) * Math.Clamp((top - ay) / dy, 0.0, 1.0);
            double to = dy == 0.0 ? bx : ax + (bx - ax) * Math.Clamp((bottom - ay) / dy, 0.0, 1.0);
            left = Math.Min(left, Math.Min(from, to));
            right = Math.Max(right, Math.Max(from, to));
        }

        return left <= right ? (left, right) : (double.NaN, double.NaN);
    }

    /// <summary>Whether the triangle touches texel (x, y), edges and corners included, by separating axes.</summary>
    private static bool TouchesTexel(ReadOnlySpan<double> xs, ReadOnlySpan<double> ys, int x, int y)
    {
        for (int e = 0; e < 3; e++)
        {
            double nx = -(ys[(e + 1) % 3] - ys[e]);
            double ny = xs[(e + 1) % 3] - xs[e];
            if (nx == 0.0 && ny == 0.0)
            {
                continue;
            }

            double triangleMin = double.MaxValue;
            double triangleMax = double.MinValue;
            for (int i = 0; i < 3; i++)
            {
                double d = xs[i] * nx + ys[i] * ny;
                triangleMin = Math.Min(triangleMin, d);
                triangleMax = Math.Max(triangleMax, d);
            }

            double boxMin = double.MaxValue;
            double boxMax = double.MinValue;
            for (int corner = 0; corner < 4; corner++)
            {
                double d = (x + (corner & 1)) * nx + (y + (corner >> 1)) * ny;
                boxMin = Math.Min(boxMin, d);
                boxMax = Math.Max(boxMax, d);
            }

            if (triangleMax < boxMin || boxMax < triangleMin)
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>A vector of doubles, for areas and flattening where floats lose too much.</summary>
internal readonly record struct Vector3D(double X, double Y, double Z)
{
    public Vector3D(Vector3 v)
        : this(v.X, v.Y, v.Z)
    {
    }

    public static Vector3D operator +(Vector3D a, Vector3D b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    public static Vector3D operator -(Vector3D a, Vector3D b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    public static Vector3D operator /(Vector3D a, double s) => new(a.X / s, a.Y / s, a.Z / s);

    public static Vector3D operator *(Vector3D a, double s) => new(a.X * s, a.Y * s, a.Z * s);

    public static double Dot(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    public static Vector3D Cross(Vector3D a, Vector3D b) =>
        new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    public double Length() => Math.Sqrt(Dot(this, this));

    public Vector3D Normalized() => this / Length();
}
