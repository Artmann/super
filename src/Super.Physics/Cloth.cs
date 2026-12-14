using System.Globalization;

namespace Super.Physics;

/// <summary>Which edges of a <see cref="Cloth.Sheet"/> are sewn on and follow the entity. Combine them with |.</summary>
[Flags]
public enum ClothEdge
{
    /// <summary>Nothing is sewn on: the sheet falls.</summary>
    None = 0,

    /// <summary>The top edge, as a banner hangs from its pole.</summary>
    Top = 1,

    /// <summary>The bottom edge.</summary>
    Bottom = 2,

    /// <summary>The left edge, as a flag is sewn to its mast.</summary>
    Left = 4,

    /// <summary>The right edge.</summary>
    Right = 8,

    /// <summary>The top left corner alone.</summary>
    TopLeft = 16,

    /// <summary>The top right corner alone.</summary>
    TopRight = 32,

    /// <summary>The two top corners, as washing hangs from a line by two pegs and sags between them.</summary>
    TopCorners = TopLeft | TopRight,
}

/// <summary>
/// A sheet of cloth on an entity, simulated by <see cref="Physics"/>. It needs a <see cref="Transform"/>. The sheet lies
/// in the entity's X-Y plane, facing +Z, with the middle of its top edge at the entity's origin and hanging down from
/// there. The edges in <see cref="Pinned"/> follow the entity every tick, so a carried flag drags behind; the rest
/// falls, swings and collides with the world's bodies. Read where its points are with
/// <see cref="PhysicsCloth.Points"/>. Changing the component, or the entity's scale, builds the sheet again from rest.
/// </summary>
public readonly record struct Cloth
{
    /// <summary>How many cells a metre of sheet has when none is given.</summary>
    public const float DefaultCellsPerMetre = 12f;

    /// <summary>The most points one sheet can have.</summary>
    public const int MaxPoints = 16384;

    private Cloth(float width, float height, Fabric fabric, ClothEdge pinned, float cellsPerMetre)
    {
        Width = width;
        Height = height;
        Fabric = fabric;
        Pinned = pinned;
        CellsPerMetre = cellsPerMetre;
    }

    /// <summary>How wide the sheet is, in metres, along the entity's X.</summary>
    public float Width { get; }

    /// <summary>How tall the sheet is, in metres, hanging down the entity's Y.</summary>
    public float Height { get; }

    /// <summary>What the sheet is made of.</summary>
    public Fabric Fabric { get; }

    /// <summary>The edges sewn to the entity.</summary>
    public ClothEdge Pinned { get; }

    /// <summary>How many cells a metre of sheet has across and down. More looks smoother and costs more.</summary>
    public float CellsPerMetre { get; }

    /// <summary>The cells across the sheet, at least 1.</summary>
    internal int Columns => Cells(Width, CellsPerMetre);

    /// <summary>The cells down the sheet, at least 1.</summary>
    internal int Rows => Cells(Height, CellsPerMetre);

    /// <summary>
    /// A <paramref name="width"/> by <paramref name="height"/> metre sheet, hanging from the entity by the
    /// <paramref name="pinned"/> edges, made of <paramref name="fabric"/> (<see cref="Fabric.Cotton"/> when none is
    /// given), with <paramref name="cellsPerMetre"/> cells a metre across and down.
    /// </summary>
    public static Cloth Sheet(float width, float height, Fabric? fabric = null, ClothEdge pinned = ClothEdge.Top, float cellsPerMetre = DefaultCellsPerMetre)
    {
        fabric ??= Fabric.Cotton;
        fabric.Check();
        if (!Numbers.IsAboveZero(width))
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "A sheet's width must be a finite number of metres above 0.");
        }

        if (!Numbers.IsAboveZero(height))
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "A sheet's height must be a finite number of metres above 0.");
        }

        if (!Numbers.IsAboveZero(cellsPerMetre))
        {
            throw new ArgumentOutOfRangeException(nameof(cellsPerMetre), cellsPerMetre, "A sheet's cells per metre must be a finite number above 0.");
        }

        var cloth = new Cloth(width, height, fabric, pinned, cellsPerMetre);
        long points = (long)(cloth.Columns + 1) * (cloth.Rows + 1);
        if (points > MaxPoints)
        {
            throw new ArgumentOutOfRangeException(nameof(cellsPerMetre), cellsPerMetre, string.Create(CultureInfo.InvariantCulture, $"A {width} by {height} metre sheet with {cellsPerMetre} cells a metre has {points} points, and {MaxPoints} is the most. Use fewer cells a metre."));
        }

        return cloth;
    }

    private static int Cells(float metres, float cellsPerMetre) => (int)Math.Clamp(MathF.Round(metres * cellsPerMetre), 1f, MaxPoints);
}
