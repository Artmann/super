using System.Numerics;

namespace Reef;

/// <summary>
/// A grid of cells over the reef that sorts the fish by cell, so a fish finds its neighbours by looking only in its own
/// cell and the cells round it. Cells side by side along X sit next to each other in the order, so each row of cells a
/// fish looks in is one unbroken run of fish, read straight through. Its arrays are allocated once.
/// </summary>
internal sealed class NeighbourGrid
{
    /// <summary>How wide a cell is, in metres.</summary>
    public const float Cell = 5f;

    /// <summary>
    /// The most runs <see cref="RunsAround"/> gives for a reach of at most <see cref="Cell"/>. That's 3 rows of 3 layers,
    /// 9 in all, but rounding can stretch a side to 4 cells for a fish just short of a cell's edge.
    /// </summary>
    public const int MostRuns = 16;

    private readonly float _radius;
    private readonly int _columns;
    private readonly int _layers;
    private readonly int[] _cellOfFish;
    private readonly int[] _cellStarts;
    private readonly int[] _cursors;
    private readonly int[] _order;
    private int _fish;

    /// <summary>A grid over a reef <paramref name="radius"/> round its middle and <paramref name="height"/> high, for that many fish.</summary>
    public NeighbourGrid(float radius, float height, int fish)
    {
        _radius = radius;
        _columns = (int)(radius * 2f / Cell) + 3;
        _layers = (int)(height / Cell) + 3;
        _cellOfFish = new int[fish];
        _order = new int[fish];
        _cellStarts = new int[_columns * _columns * _layers + 1];
        _cursors = new int[_cellStarts.Length];
    }

    /// <summary>
    /// The fish in cell order, filled by <see cref="Sort"/>. Fish in the same cell keep the order they were added in, so
    /// the order is the same every time for the same fish.
    /// </summary>
    public ReadOnlySpan<int> Order => _order.AsSpan(0, _fish);

    /// <summary>Empties every cell.</summary>
    public void Clear()
    {
        Array.Clear(_cellStarts);
        _fish = 0;
    }

    /// <summary>Puts fish <paramref name="fish"/> in the cell at <paramref name="position"/>. Fish are added as 0, 1, 2 and on.</summary>
    public void Add(int fish, Vector3 position)
    {
        int cell = CellOf(position);
        _cellOfFish[fish] = cell;
        _cellStarts[cell + 1]++;
        _fish = fish + 1;
    }

    /// <summary>Puts the fish added since <see cref="Clear"/> in cell order, ready for <see cref="Order"/> and <see cref="RunsAround"/>.</summary>
    public void Sort()
    {
        for (int cell = 1; cell < _cellStarts.Length; cell++)
        {
            _cellStarts[cell] += _cellStarts[cell - 1];
        }

        Array.Copy(_cellStarts, _cursors, _cellStarts.Length);
        for (int fish = 0; fish < _fish; fish++)
        {
            _order[_cursors[_cellOfFish[fish]]++] = fish;
        }
    }

    /// <summary>
    /// Fills <paramref name="runs"/> with the places in <see cref="Order"/> of every fish in a cell that holds a point
    /// within <paramref name="reach"/> of <paramref name="position"/>, one run for each row of cells, and gives how many
    /// there are, up to <see cref="MostRuns"/> for a reach of at most <see cref="Cell"/>. A fish that sees half a cell
    /// reads at most 4 runs, of at most 2 cells each.
    /// </summary>
    public int RunsAround(Vector3 position, float reach, Span<Run> runs)
    {
        int count = 0;
        int lastY = Math.Min(CellIndex(position.Y + reach), _layers - 1);
        int firstZ = Math.Max(CellIndex(position.Z + _radius - reach), 0);
        int lastZ = Math.Min(CellIndex(position.Z + _radius + reach), _columns - 1);
        int firstX = Math.Max(CellIndex(position.X + _radius - reach), 0);
        int lastX = Math.Min(CellIndex(position.X + _radius + reach), _columns - 1);
        for (int y = Math.Max(CellIndex(position.Y - reach), 0); y <= lastY; y++)
        {
            for (int z = firstZ; z <= lastZ; z++)
            {
                int row = (y * _columns + z) * _columns;
                runs[count++] = new Run(_cellStarts[row + firstX], _cellStarts[row + lastX + 1]);
            }
        }

        return count;
    }

    private int CellOf(Vector3 position) =>
        (CellIndex(position.Y) * _columns + CellIndex(position.Z + _radius)) * _columns + CellIndex(position.X + _radius);

    // The first cell is a margin, so neighbours just outside the area are safe to reach.
    private static int CellIndex(float metres) => Math.Max((int)(metres / Cell) + 1, 0);

    /// <summary>The fish from place <see cref="Start"/> in <see cref="Order"/> up to, but not including, <see cref="End"/>.</summary>
    public readonly record struct Run(int Start, int End);
}
