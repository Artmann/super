using System.Runtime.Intrinsics;

namespace Super.Materials;

/// <summary>What a <see cref="Noise.Cells"/> image shows.</summary>
public enum CellOutput
{
    /// <summary>The distance to the nearest point.</summary>
    F1,

    /// <summary>The distance to the second nearest point.</summary>
    F2,

    /// <summary>The second distance minus the first: 0 on the borders between cells.</summary>
    Edge,

    /// <summary>A random value per cell.</summary>
    Id,
}

/// <summary>Noise generators. Every one tiles.</summary>
public static class Noise
{
    /// <summary>
    /// Gradient noise from 0 to 1. Octave <c>o</c> has a wrapping lattice of <c>scale * 2^o</c> cells,
    /// and each octave counts <paramref name="persistence"/> times as much as the one before.
    /// </summary>
    public static Gray Perlin(int scale, int octaves = 1, float persistence = 0.5f, int? seed = null)
    {
        Arguments.AtLeast(scale, 1, nameof(scale));
        Arguments.Between(octaves, 1, 12, nameof(octaves));

        return new Gray(new PerlinNode(new PerlinLattice(scale, scale, new Direction(1, 0, 0f)), octaves, persistence, seed));
    }

    /// <summary>
    /// <see cref="Perlin"/> stretched <paramref name="stretch"/> times longer along <paramref name="angle"/> (degrees,
    /// counter-clockwise from +x) than across it, for grain, streaks and brushed metal. So that it tiles, the angle snaps
    /// to the nearest direction whose run and rise are whole numbers from -4 to 4 (see <see cref="Directions"/>).
    /// Along a direction of run a and rise b the noise repeats every 1/√(a² + b²) of the image, so the cell counts are
    /// <c>scale / √(a² + b²)</c> across and that divided by <paramref name="stretch"/> along, rounded, at least 1.
    /// Since there is at least one cell along, the stretch reaches at most about <c>scale / √(a² + b²)</c>, which on
    /// steep diagonals is less than the default 8. Each octave counts half as much as the one before (persistence 0.5).
    /// </summary>
    public static Gray Directional(int scale, float angle = 0f, float stretch = 8f, int octaves = 3, int? seed = null)
    {
        Arguments.AtLeast(scale, 1, nameof(scale));
        Arguments.AtLeast(stretch, 1f, nameof(stretch));
        Arguments.Between(octaves, 1, 12, nameof(octaves));

        var direction = Directions.Snap(angle, nameof(angle));
        var across = Math.Max(1, (int)MathF.Floor(scale / direction.Length + 0.5f));
        var along = Math.Max(1, (int)MathF.Floor(scale / (direction.Length * stretch) + 0.5f));

        return new Gray(new PerlinNode(new PerlinLattice(along, across, direction), octaves, 0.5f, seed));
    }

    /// <summary>
    /// Cellular noise: one point in each of <c>scale x scale</c> cells. Distances are in cell widths, up to 1.
    /// <paramref name="jitter"/> is how far a point strays from the middle of its cell, 0 to 1.
    /// </summary>
    public static Gray Cells(int scale, CellOutput output = CellOutput.F1, float jitter = 1f, int? seed = null)
    {
        Arguments.AtLeast(scale, 1, nameof(scale));
        Arguments.Between(jitter, 0f, 1f, nameof(jitter));

        return new Gray(new CellsNode(scale, output, jitter, seed));
    }

    /// <summary>One random value from 0 to 1 per pixel.</summary>
    public static Gray White(int? seed = null) => new(new WhiteNode(seed));
}

/// <summary>
/// The coarsest octave's lattice of a <see cref="PerlinNode"/>: <paramref name="Along"/> cells per period along
/// <paramref name="Direction"/> and <paramref name="Across"/> across it. With a direction of run a and rise b, the
/// lattice coordinates are <c>s = a u - b v</c> and <c>t = b u + a v</c> (v points down the image, rise up), which move
/// by whole numbers when u or v does, so the noise tiles.
/// </summary>
readonly record struct PerlinLattice(int Along, int Across, Direction Direction);

sealed class PerlinNode : Node
{
    // Above this many lattice points per side the gradients are worked out per pixel instead of stored.
    const int TableLimit = 512;

    readonly int _along;
    readonly int _across;
    readonly Direction _direction;
    readonly int _octaves;
    readonly float _persistence;

    /// <summary>
    /// Noise of <paramref name="octaves"/> octaves on <paramref name="lattice"/>, each octave counting
    /// <paramref name="persistence"/> times as much as the one before.
    /// </summary>
    public PerlinNode(PerlinLattice lattice, int octaves, float persistence, int? seed) : base(1)
    {
        (_along, _across, _direction) = lattice;
        _octaves = octaves;
        _persistence = persistence;

        UseSeed(seed);
    }

    internal override void Evaluate(EvaluationContext context, float[][] inputs, float[] output)
    {
        var size = context.Size;
        var (octaves, total) = MakeOctaves();

        // The octaves are independent, so their spread adds as the root of the sum of squares. Dividing by that keeps
        // the spread the same however many octaves there are. 0.8 puts about 3 standard deviations across 0..1.
        var scale = 0.8f / MathF.Sqrt(total);
        var a = _direction.Run;
        var b = _direction.Rise;

        context.Rows(y =>
        {
            var v = (y + 0.5f) / size;
            var done = context.Wide && PerlinEight.Works ? Eights(octaves, scale, y, output.AsSpan(y * size, size)) : 0;

            for (var x = done; x < size; x++)
            {
                var u = (x + 0.5f) / size;
                var s = a * u - b * v;
                var t = b * u + a * v;
                var sum = 0f;

                s -= MathF.Floor(s);
                t -= MathF.Floor(t);

                foreach (var octave in octaves)
                {
                    sum += octave.Amplitude * Sample(octave, s, t);
                }

                output[y * size + x] = Math.Clamp(0.5f + sum * scale, 0f, 1f);
            }
        });
    }

    /// <summary>
    /// Row <paramref name="y"/> eight pixels at a time, with the same arithmetic as the loop in <see cref="Evaluate"/>.
    /// Returns how many pixels it filled in; the few left over at the end of the row are that loop's.
    /// </summary>
    int Eights(PerlinOctave[] octaves, float scale, int y, Span<float> row)
    {
        var size = Vector256.Create((float)row.Length);
        var half = Vector256.Create(0.5f);
        var v = Vector256.Create((y + 0.5f) / row.Length);
        var a = Vector256.Create((float)_direction.Run);
        var b = Vector256.Create((float)_direction.Rise);
        var steps = Vector256.Create(0f, 1f, 2f, 3f, 4f, 5f, 6f, 7f);
        var x = 0;

        for (; x <= row.Length - 8; x += 8)
        {
            var u = (Vector256.Create((float)x) + steps + half) / size;
            var s = a * u - b * v;
            var t = b * u + a * v;
            var sum = Vector256<float>.Zero;

            s -= Vector256.Floor(s);
            t -= Vector256.Floor(t);

            foreach (var octave in octaves)
            {
                var value = octave.GradientX is null ? Singly(octave, s, t) : PerlinEight.Sample(octave, s, t);

                sum += Vector256.Create(octave.Amplitude) * value;
            }

            PerlinEight.Clamped(half + sum * Vector256.Create(scale)).CopyTo(row[x..]);
        }

        return x;
    }

    /// <summary>An octave too fine to have its gradients stored, one place at a time.</summary>
    static Vector256<float> Singly(in PerlinOctave octave, Vector256<float> s, Vector256<float> t)
    {
        Span<float> values = stackalloc float[8];

        for (var i = 0; i < 8; i++)
        {
            values[i] = Sample(octave, s.GetElement(i), t.GetElement(i));
        }

        return Vector256.Create<float>(values);
    }

    /// <summary>Each octave twice as fine as the last, at <c>_persistence</c> times its strength, and the sum of their squared strengths.</summary>
    (PerlinOctave[] Octaves, float Total) MakeOctaves()
    {
        var octaves = new PerlinOctave[_octaves];
        var amplitude = 1f;
        var total = 0f;

        for (var o = 0; o < _octaves; o++)
        {
            var cellsX = _along << o;
            var cellsY = _across << o;
            var seed = Seed + (ulong)o * 0x9E3779B97F4A7C15UL;
            var small = cellsX <= TableLimit && cellsY <= TableLimit;
            var (gradientX, gradientY) = small ? Gradients(cellsX, cellsY, seed) : (null, null);

            octaves[o] = new PerlinOctave(cellsX, cellsY, seed, amplitude, gradientX, gradientY);
            total += amplitude * amplitude;
            amplitude *= _persistence;
        }

        return (octaves, total);
    }

    static (float[]?, float[]?) Gradients(int cellsX, int cellsY, ulong seed)
    {
        var across = new float[cellsX * cellsY];
        var down = new float[cellsX * cellsY];

        for (var j = 0; j < cellsY; j++)
        {
            for (var i = 0; i < cellsX; i++)
            {
                (across[j * cellsX + i], down[j * cellsX + i]) = Gradient(seed, i, j);
            }
        }

        return (across, down);
    }

    static (float, float) Gradient(ulong seed, int i, int j)
    {
        var angle = Hash.Unit(seed, i, j) * (2f * MathF.PI);

        return (DMath.Cos(angle), DMath.Sin(angle));
    }

    // u and v are from 0 up to 1, one period of the lattice.
    static float Sample(in PerlinOctave octave, float u, float v)
    {
        var px = u * octave.CellsX;
        var py = v * octave.CellsY;
        var fx0 = MathF.Floor(px);
        var fy0 = MathF.Floor(py);

        // Rounding can carry a value just under 1 up to a whole period.
        var x0 = Sampling.Wrap((int)fx0, octave.CellsX);
        var y0 = Sampling.Wrap((int)fy0, octave.CellsY);
        var x1 = x0 + 1 == octave.CellsX ? 0 : x0 + 1;
        var y1 = y0 + 1 == octave.CellsY ? 0 : y0 + 1;
        var fx = px - fx0;
        var fy = py - fy0;

        var n00 = Corner(octave, x0, y0, fx, fy);
        var n10 = Corner(octave, x1, y0, fx - 1f, fy);
        var n01 = Corner(octave, x0, y1, fx, fy - 1f);
        var n11 = Corner(octave, x1, y1, fx - 1f, fy - 1f);

        var sx = Fade(fx);
        var sy = Fade(fy);
        var top = n00 + sx * (n10 - n00);
        var bottom = n01 + sx * (n11 - n01);

        return top + sy * (bottom - top);
    }

    static float Corner(in PerlinOctave octave, int i, int j, float dx, float dy)
    {
        var at = j * octave.CellsX + i;
        var (gx, gy) = octave.GradientX is { } across ? (across[at], octave.GradientY![at]) : Gradient(octave.Seed, i, j);

        return gx * dx + gy * dy;
    }

    static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);
}

sealed class CellsNode : Node
{
    // Above this many cells per side the points are worked out per pixel instead of stored.
    const int TableLimit = 512;

    readonly int _scale;
    readonly CellOutput _output;
    readonly float _jitter;

    public CellsNode(int scale, CellOutput output, float jitter, int? seed) : base(1)
    {
        _scale = scale;
        _output = output;
        _jitter = jitter;

        UseSeed(seed);
    }

    internal override void Evaluate(EvaluationContext context, float[][] inputs, float[] output)
    {
        var size = context.Size;
        var points = context.Wide && _scale <= TableLimit ? Points() : null;

        context.Rows(y =>
        {
            var py = (y + 0.5f) / size * _scale;

            for (var x = 0; x < size; x++)
            {
                var px = (x + 0.5f) / size * _scale;
                var (f1, f2, id) = Nearest(px, py, points);

                var value = _output switch
                {
                    CellOutput.F1 => f1,
                    CellOutput.F2 => f2,
                    CellOutput.Edge => f2 - f1,
                    _ => id,
                };

                output[y * size + x] = Math.Min(value, 1f);
            }
        });
    }

    /// <summary>Every cell's point, worked out once instead of at each pixel near it.</summary>
    CellPoint[] Points()
    {
        var points = new CellPoint[_scale * _scale];

        for (var y = 0; y < _scale; y++)
        {
            for (var x = 0; x < _scale; x++)
            {
                points[y * _scale + x] = Point(x, y);
            }
        }

        return points;
    }

    /// <summary>How far the point of cell (<paramref name="x"/>, <paramref name="y"/>) sits from the cell's middle, and the cell's id.</summary>
    CellPoint Point(int x, int y)
    {
        var seedY = Seed + 0xD1B54A32D192ED03UL;
        var seedId = Seed + 0x8CB92BA72F3D8DD7UL;

        return new CellPoint((Hash.Unit(Seed, x, y) - 0.5f) * _jitter, (Hash.Unit(seedY, x, y) - 0.5f) * _jitter, Hash.Unit(seedId, x, y));
    }

    /// <summary>
    /// The distances to the nearest and second nearest cell points round the place, and the nearest cell's id, from
    /// the cell it's in and the eight round it. <paramref name="points"/> is <see cref="Points"/>, or null to work
    /// each point out here.
    /// </summary>
    (float F1, float F2, float Id) Nearest(float px, float py, CellPoint[]? points)
    {
        var cx = (int)MathF.Floor(px);
        var cy = (int)MathF.Floor(py);
        var middleX = Sampling.Wrap(cx, _scale);
        var middleY = Sampling.Wrap(cy, _scale);
        var f1 = float.MaxValue;
        var f2 = float.MaxValue;
        var id = 0f;

        for (var dy = -1; dy <= 1; dy++)
        {
            var wy = Beside(middleY, dy);

            for (var dx = -1; dx <= 1; dx++)
            {
                var wx = Beside(middleX, dx);
                var point = points is null ? Point(wx, wy) : points[wy * _scale + wx];
                var ddx = cx + dx + 0.5f + point.X - px;
                var ddy = cy + dy + 0.5f + point.Y - py;
                var distance = MathF.Sqrt(ddx * ddx + ddy * ddy);

                if (distance < f1)
                {
                    f2 = f1;
                    f1 = distance;
                    id = point.Id;
                }
                else if (distance < f2)
                {
                    f2 = distance;
                }
            }
        }

        return (f1, f2, id);
    }

    /// <summary>The cell one <paramref name="step"/> (-1, 0 or 1) from <paramref name="cell"/>, wrapping round the edges.</summary>
    int Beside(int cell, int step)
    {
        var beside = cell + step;

        if (beside < 0)
        {
            return beside + _scale;
        }

        return beside >= _scale ? beside - _scale : beside;
    }

    readonly record struct CellPoint(float X, float Y, float Id);
}

sealed class WhiteNode : Node
{
    public WhiteNode(int? seed) : base(1)
    {
        UseSeed(seed);
    }

    internal override void Evaluate(EvaluationContext context, float[][] inputs, float[] output)
    {
        var size = context.Size;

        context.Rows(y =>
        {
            for (var x = 0; x < size; x++)
            {
                output[y * size + x] = Hash.Unit(Seed, x, y);
            }
        });
    }
}
