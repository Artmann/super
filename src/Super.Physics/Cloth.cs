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

    /// <summary>
    /// The middle of the top edge alone: the point there, or the two either side of it when the sheet has an odd
    /// number of columns. With <see cref="TopCorners"/> it hangs a banner from three rings.
    /// </summary>
    TopMiddle = 64,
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
        CollidesWith = LayerBits.All;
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

    /// <summary>
    /// How much longer the middle of the sheet is than its sides, in metres, so its bottom edge comes to a point like a
    /// pennant's. 0, the default, is a square bottom. Set it with <see cref="Pointed"/>.
    /// </summary>
    public float Point { get; private init; }

    /// <summary>
    /// How much more cloth there is across the sheet than <see cref="Width"/>, as a share of it, so it gathers between
    /// its pinned points and hangs in folds. 0, the default, is none. Set it with <see cref="Gathered"/>.
    /// </summary>
    public float Gather { get; private init; }

    /// <summary>
    /// The layers whose colliders the sheet bumps into, as bits: every layer unless set with <see cref="CollidingWith"/>.
    /// Both sides must say yes, so a body that leaves out <see cref="Collider.DefaultLayer"/>, the layer cloth is on,
    /// passes through it. Cloth never bumps into a <see cref="Trigger"/>.
    /// </summary>
    public uint CollidesWith { get; private init; }

    /// <summary>The cells across the sheet, at least 1.</summary>
    internal int Columns => Cells(Width * (1f + Gather), CellsPerMetre);

    /// <summary>The cells down the middle of the sheet, at least 1.</summary>
    internal int Rows => Cells(Height + Point, CellsPerMetre);

    /// <summary>
    /// A <paramref name="width"/> by <paramref name="height"/> metre sheet, hanging from the entity by the
    /// <paramref name="pinned"/> edges, made of <paramref name="fabric"/> (<see cref="Fabric.Cotton"/> when none is
    /// given), with <paramref name="cellsPerMetre"/> cells a metre across and down.
    /// </summary>
    public static Cloth Sheet(float width, float height, Fabric? fabric = null, ClothEdge pinned = ClothEdge.Top, float cellsPerMetre = DefaultCellsPerMetre)
    {
        fabric ??= Fabric.Cotton;
        FabricCheck.Check(fabric);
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

        return new Cloth(width, height, fabric, pinned, cellsPerMetre).Fits(nameof(cellsPerMetre), cellsPerMetre);
    }

    /// <summary>
    /// This sheet with its bottom edge cut to a point <paramref name="depth"/> metres below its bottom corners, in the
    /// middle, as a pennant's is. The sides stay <see cref="Height"/> tall and the bottom runs straight from each corner
    /// to the point. The sheet has as many rows as its middle needs, so a deep point adds points.
    /// </summary>
    public Cloth Pointed(float depth)
    {
        if (!Numbers.IsZeroOrMore(depth))
        {
            throw new ArgumentOutOfRangeException(nameof(depth), depth, "A sheet's point must be a finite number of metres, 0 or more.");
        }

        return (this with { Point = depth }).Fits(nameof(depth), depth);
    }

    /// <summary>
    /// This sheet with <paramref name="share"/> more cloth across it than its <see cref="Width"/>: 0.2 is a fifth more.
    /// Its pinned points still sit where they would on a sheet <see cref="Width"/> wide, so the cloth between them has
    /// nowhere to go but to fold, down or out of the sheet. A banner hung from three rings droops between them, and a
    /// hammock sewn to its bars at the left and right edges sags between them. An edge pinned along its whole length
    /// crumples, as the extra cloth along it has nowhere to go. The unpinned points start out spread to
    /// the full width, bowed a little to the sheet's back, -Z, so the extra cloth folds out of the sheet that way
    /// instead of crumpling inside it. A hammock lying face up sags down.
    /// </summary>
    public Cloth Gathered(float share)
    {
        if (!Numbers.IsZeroOrMore(share))
        {
            throw new ArgumentOutOfRangeException(nameof(share), share, "A sheet's gather must be a finite share, 0 or more.");
        }

        return (this with { Gather = share }).Fits(nameof(share), share);
    }

    /// <summary>This sheet, bumping into the colliders on <paramref name="layers"/> alone. 0 passes through everything.</summary>
    public Cloth CollidingWith(uint layers)
    {
        if ((layers & ~LayerBits.All) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(layers), layers, $"A sheet collides with layers {layers}; layers are bits 0 to 15.");
        }

        return this with { CollidesWith = layers };
    }

    /// <summary>This sheet, or an exception naming <paramref name="name"/> when it has more than <see cref="MaxPoints"/> points.</summary>
    private Cloth Fits(string name, float value)
    {
        long points = (long)(Columns + 1) * (Rows + 1);
        if (points > MaxPoints)
        {
            throw new ArgumentOutOfRangeException(name, value, string.Create(CultureInfo.InvariantCulture, $"A {Width * (1f + Gather)} by {Height + Point} metre sheet with {CellsPerMetre} cells a metre has {points} points, and {MaxPoints} is the most. Use fewer cells a metre."));
        }

        return this;
    }

    private static int Cells(float metres, float cellsPerMetre) => (int)Math.Clamp(MathF.Round(metres * cellsPerMetre), 1f, MaxPoints);
}
