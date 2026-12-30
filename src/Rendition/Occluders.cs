using System.Numerics;

namespace Rendition;

/// <summary>Where a camera was when it saw something: what it drew with, and its eye.</summary>
internal readonly record struct OccluderCamera(Matrix4x4 ViewProjection, Vector3 Eye)
{
    /// <summary>Whether far things look smaller to it. From a camera without, nothing is ever hidden; see <see cref="Occluders"/>.</summary>
    public bool HasPerspective => new Vector3(ViewProjection.M14, ViewProjection.M24, ViewProjection.M34).LengthSquared() >= 0.25f;
}

/// <summary>
/// What hides what from the camera: for each cell of a coarse grid over the screen, how far the farthest thing seen in
/// it was. A ball wholly behind that, in every cell it covers, can't be seen and needn't be drawn.
/// </summary>
/// <remarks>
/// What was seen is a few frames old, because the depth comes back from the GPU late, so <see cref="Take"/> moves it to
/// where the camera is now. Wherever that leaves doubt the cell hides nothing: a cell nothing landed in, the cells
/// round it, and everything when the camera has no perspective.
/// </remarks>
internal sealed class Occluders
{
    /// <summary>Cells across the screen. <c>occluders.comp</c> writes this many.</summary>
    public const int Width = 128;

    /// <summary>Cells down the screen.</summary>
    public const int Height = 72;

    public const int Cells = Width * Height;

    // A cell nothing landed in, until the gaps are closed. Distances are never negative.
    private const float Empty = -1f;

    // A cell that hides nothing, the sky included.
    private const float Open = float.PositiveInfinity;

    // The camera may have moved this share of the way to a thing and still trust it. Past that it could be looking at
    // the thing's back, which may not be drawn at all.
    private const float Parallax = 0.25f;

    // Two neighbours this close in distance are one surface, so a gap between them is the surface too.
    private const float Similar = 1.25f;

    // How much further than the cell a ball must be, for the depth's rounding and a surface's slope across the cell.
    private const float Bias = 1.02f;

    private const float Nearest = 1e-3f;

    private readonly float[] _cells = new float[Cells];
    private readonly float[] _scratch = new float[Cells];

    // The cell each captured cell lands in, or -1 for none.
    private readonly int[] _targets = new int[Cells];
    private static readonly float[] Columns = MakeColumns();
    private Matrix4x4 _viewProjection;
    private float _across;
    private float _down;
    private bool _any;

    /// <summary>Forgets what was seen, so nothing is hidden.</summary>
    public void Clear()
    {
        _any = false;
    }

    /// <summary>
    /// Takes what a camera saw and moves it to where the camera is now.
    /// </summary>
    /// <param name="depths">The smallest reversed depth in each cell, row by row from the top, with the sky 0.</param>
    /// <param name="then">The camera that saw it.</param>
    /// <param name="now">The camera the balls are tested from.</param>
    public void Take(ReadOnlySpan<float> depths, in OccluderCamera then, in OccluderCamera now)
    {
        _any = false;
        Matrix4x4 to = now.ViewProjection;
        if (depths.Length != Cells || !now.HasPerspective || !Matrix4x4.Invert(then.ViewProjection, out Matrix4x4 back))
        {
            return;
        }

        _viewProjection = to;
        _across = new Vector3(to.M11, to.M21, to.M31).Length();
        _down = new Vector3(to.M12, to.M22, to.M32).Length();
        Land(depths, back, back * to, Vector3.Distance(then.Eye, now.Eye));
        Mend();
        Spread();
        _any = true;
    }

    /// <summary>Whether everything in the ball (centre and radius) is behind what the camera saw.</summary>
    public bool Hides(Vector4 ball)
    {
        if (!_any)
        {
            return false;
        }

        Vector4 centre = Vector4.Transform(new Vector4(ball.X, ball.Y, ball.Z, 1f), _viewProjection);
        float near = centre.W - ball.W;
        if (!(near > Nearest))
        {
            return false;
        }

        float far = centre.W + ball.W;
        (int left, int right) = Span(centre.X, _across * ball.W, near, far, Width);
        (int top, int bottom) = Span(centre.Y, _down * ball.W, near, far, Height);
        return Behind(left, right, top, bottom, near);
    }

    /// <summary>
    /// Whether everything in a box is behind what the camera saw: the box is centred on <paramref name="center"/> and
    /// reaches <paramref name="half"/> each way, both before <paramref name="transform"/> puts it in the world. A box
    /// fits most things closer than a ball does, so it is hidden more often.
    /// </summary>
    public bool Hides(Vector3 center, Vector3 half, in Matrix4x4 transform)
    {
        if (!_any)
        {
            return false;
        }

        var toClip = transform * _viewProjection;
        float near = float.PositiveInfinity;
        var low = new Vector2(float.PositiveInfinity);
        var high = new Vector2(float.NegativeInfinity);
        for (int corner = 0; corner < 8; corner++)
        {
            var at = center + half * new Vector3((corner & 1) * 2 - 1, (corner >> 1 & 1) * 2 - 1, (corner >> 2) * 2 - 1);
            Vector4 clip = Vector4.Transform(new Vector4(at, 1f), toClip);
            if (!(clip.W > Nearest))
            {
                return false;
            }

            var on = new Vector2(clip.X, clip.Y) / clip.W;
            low = Vector2.Min(low, on);
            high = Vector2.Max(high, on);
            near = MathF.Min(near, clip.W);
        }

        return Behind(Cell(low.X, Width), Cell(high.X, Width), Cell(low.Y, Height), Cell(high.Y, Height), near);
    }

    private static int Cell(float on, int cells) => (int)Math.Clamp((on * 0.5f + 0.5f) * cells, 0f, cells - 1f);

    // Whether something whose nearest point is this far away is further than every cell of a rectangle of them.
    private bool Behind(int left, int right, int top, int bottom, float near)
    {
        for (int y = top; y <= bottom; y++)
        {
            int row = y * Width;
            for (int x = left; x <= right; x++)
            {
                if (!(near > _cells[row + x] * Bias))
                {
                    return false;
                }
            }
        }

        return true;
    }

    // The cells a ball covers along one axis: its middle and reach before the divide, and its nearest and farthest depth.
    private static (int First, int Last) Span(float middle, float reach, float near, float far, int cells)
    {
        float low = middle - reach;
        float high = middle + reach;
        float first = (low < 0f ? low / near : low / far) * 0.5f + 0.5f;
        float last = (high > 0f ? high / near : high / far) * 0.5f + 0.5f;
        return ((int)Math.Clamp(first * cells, 0f, cells - 1f), (int)Math.Clamp(last * cells, 0f, cells - 1f));
    }

    // Puts each cell's depth where the camera sees it now, keeping the farthest of those that share a cell.
    private void Land(ReadOnlySpan<float> depths, in Matrix4x4 back, in Matrix4x4 across, float moved)
    {
        // First where each cell lands and how far away it is there, several cells at a time: this is most of the
        // work. A cell's place now is a sum of one part for its column, one for its depth and one for its row.
        var (width, height, zero) = (new Vector<float>(Width), new Vector<float>(Height), Vector<float>.Zero);
        for (int cell = 0; cell < Cells; cell += Vector<float>.Count)
        {
            float y = (cell / Width + 0.5f) / Height * 2f - 1f;
            var x = new Vector<float>(Columns, cell % Width);
            var depth = new Vector<float>(depths[cell..]);

            // One over how far away it was, and 0 for the sky.
            var closeness = x * back.M14 + depth * back.M34 + new Vector<float>(y * back.M24 + back.M44);
            var w = x * across.M14 + depth * across.M34 + new Vector<float>(y * across.M24 + across.M44);
            var column = x * across.M11 + depth * across.M31 + new Vector<float>(y * across.M21 + across.M41);
            var row = x * across.M12 + depth * across.M32 + new Vector<float>(y * across.M22 + across.M42);
            column = (column / w * 0.5f + new Vector<float>(0.5f)) * width;
            row = (row / w * 0.5f + new Vector<float>(0.5f)) * height;
            var lands = Vector.GreaterThan(w, zero) & ~Vector.GreaterThan(closeness * moved, new Vector<float>(Parallax))
                & Vector.GreaterThanOrEqual(column, zero) & Vector.LessThan(column, width)
                & Vector.GreaterThanOrEqual(row, zero) & Vector.LessThan(row, height);
            var target = Vector.ConvertToInt32(row) * Width + Vector.ConvertToInt32(column);
            Vector.ConditionalSelect(lands, target, new Vector<int>(-1)).CopyTo(_targets, cell);
            Vector.ConditionalSelect(Vector.GreaterThan(closeness, zero), w / closeness, new Vector<float>(Open)).CopyTo(_scratch, cell);
        }

        Array.Fill(_cells, Empty);
        for (int cell = 0; cell < Cells; cell++)
        {
            int target = _targets[cell];
            if (target >= 0 && _scratch[cell] > _cells[target])
            {
                _cells[target] = _scratch[cell];
            }
        }
    }

    // Each column's middle across the screen, from -1 at the left edge to 1 at the right.
    private static float[] MakeColumns()
    {
        var columns = new float[Width];
        for (int x = 0; x < Width; x++)
        {
            columns[x] = (x + 0.5f) / Width * 2f - 1f;
        }

        return columns;
    }

    // Closes the gaps one cell wide that open when a surface comes closer and its cells spread out: across first, so
    // that a whole row of gaps has neighbours above and below.
    private void Mend()
    {
        for (int y = 0; y < Height; y++)
        {
            for (int x = 1; x < Width - 1; x++)
            {
                Mend(y * Width + x, 1);
            }
        }

        for (int cell = Width; cell < Cells - Width; cell++)
        {
            Mend(cell, Width);
        }
    }

    // A gap between a near thing and a far one is what the near thing was hiding, and stays a gap.
    private void Mend(int cell, int step)
    {
        float before = _cells[cell - step];
        float after = _cells[cell + step];
        if (_cells[cell] >= 0f || before < 0f || after < 0f)
        {
            return;
        }

        float far = MathF.Max(before, after);
        if (far <= MathF.Min(before, after) * Similar)
        {
            _cells[cell] = far;
        }
    }

    // Makes each cell as far as the farthest of the nine round it, a gap being endlessly far. A thing's edge isn't
    // known closer than a cell, and has moved on screen since it was seen.
    private void Spread()
    {
        for (int y = 0; y < Height; y++)
        {
            int row = y * Width;
            for (int x = 0; x < Width; x++)
            {
                float far = Far(_cells[row + x]);
                far = x > 0 ? MathF.Max(far, Far(_cells[row + x - 1])) : far;
                _scratch[row + x] = x < Width - 1 ? MathF.Max(far, Far(_cells[row + x + 1])) : far;
            }
        }

        for (int cell = 0; cell < Cells; cell++)
        {
            float far = _scratch[cell];
            far = cell >= Width ? MathF.Max(far, _scratch[cell - Width]) : far;
            _cells[cell] = cell < Cells - Width ? MathF.Max(far, _scratch[cell + Width]) : far;
        }
    }

    private static float Far(float cell) => cell < 0f ? Open : cell;
}
