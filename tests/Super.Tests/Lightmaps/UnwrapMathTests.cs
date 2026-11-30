using Super.Testing;
using Rendition;

namespace Super.Tests;

public class UnwrapMathTests
{
    private const int Size = 32;

    [Theory]
    [Seeds(20)]
    public void Touched_rows_hold_exactly_the_texels_the_triangle_touches(int seed)
    {
        var random = new Random(seed);
        var rows = new List<(int Y, int From, int To)>();
        for (int triangle = 0; triangle < 200; triangle++)
        {
            double[] xs = [Corner(random), Corner(random), Corner(random)];
            double[] ys = [Corner(random), Corner(random), Corner(random)];

            UnwrapMath.TouchedRows(xs, ys, Size, rows);

            var found = rows.SelectMany(row => Enumerable.Range(row.From, row.To - row.From + 1).Select(x => (x, row.Y)));
            Assert.Equal(EveryTexelTouched(xs, ys).Order(), found.Order());
        }
    }

    /// <summary>
    /// A corner on or a little past the page, often on a texel line or a half texel, where a triangle only just touches
    /// the texels beside it.
    /// </summary>
    private static double Corner(Random random)
    {
        double at = random.NextDouble() * (Size + 8) - 4;
        return random.Next(3) switch
        {
            0 => Math.Round(at),
            1 => Math.Round(at * 2) / 2,
            _ => at,
        };
    }

    /// <summary>
    /// Every texel on the page the closed triangle meets, tested one by one by separating axes, among the texels its
    /// corners are in and those between: a triangle that only touches a texel's right or bottom side doesn't count it.
    /// </summary>
    private static List<(int X, int Y)> EveryTexelTouched(double[] xs, double[] ys)
    {
        var touched = new List<(int X, int Y)>();
        for (int y = Texel(ys.Min()); y <= Texel(ys.Max()); y++)
        {
            for (int x = Texel(xs.Min()); x <= Texel(xs.Max()); x++)
            {
                if (Meets(xs, ys, x, y))
                {
                    touched.Add((x, y));
                }
            }
        }

        return touched;
    }

    private static int Texel(double at) => Math.Clamp((int)Math.Floor(at), 0, Size - 1);

    private static bool Meets(double[] xs, double[] ys, int x, int y)
    {
        // The texel's own axes, then each edge's normal.
        if (xs.Max() < x || xs.Min() > x + 1 || ys.Max() < y || ys.Min() > y + 1)
        {
            return false;
        }

        for (int e = 0; e < 3; e++)
        {
            double nx = -(ys[(e + 1) % 3] - ys[e]);
            double ny = xs[(e + 1) % 3] - xs[e];
            var triangle = Enumerable.Range(0, 3).Select(i => xs[i] * nx + ys[i] * ny).ToArray();
            var box = Enumerable.Range(0, 4).Select(c => (x + (c & 1)) * nx + (y + (c >> 1)) * ny).ToArray();
            if (triangle.Max() < box.Min() || box.Max() < triangle.Min())
            {
                return false;
            }
        }

        return true;
    }
}
