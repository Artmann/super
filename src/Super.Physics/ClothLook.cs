namespace Super.Physics;

/// <summary>
/// Draws an entity's <see cref="Cloth"/> with <see cref="Surface"/>, on both sides, where the cloth is as the frame
/// blends between ticks. Its texture runs across the sheet from the top left corner at (0, 0) to the bottom right at
/// (1, 1), and shows mirrored on the back, as a printed banner does. A sheet without one isn't drawn, so the game can
/// draw its points itself. Needs the game's <see cref="Graphics"/>, so it draws in a game made with
/// <c>AddSuperPhysics</c>.
/// </summary>
[SceneComponent]
public readonly record struct ClothLook(Surface Surface)
{
    /// <summary>
    /// How thick the sheet is drawn, in metres. 0, the default, draws it paper thin. Above 0 the two sides are drawn
    /// apart by this much with a rim around the edges, so a heavy banner or a towel looks like it has body. It doesn't
    /// change how the cloth moves or collides: that's <see cref="Fabric.Thickness"/>.
    /// </summary>
    public float Thickness
    {
        get;
        init
        {
            if (!Numbers.IsZeroOrMore(value))
            {
                throw new ArgumentOutOfRangeException(nameof(Thickness), value, "A cloth's drawn thickness must be a finite number of metres, 0 or more.");
            }

            field = value;
        }
    }

    /// <summary>A rope drawn along some of the sheet's edges, as a hammock's edges are corded, or none.</summary>
    public ClothRope? Rope { get; init; }
}

/// <summary>
/// A rope drawn along some edges of a sheet, moving with the cloth.
/// Only <see cref="ClothEdge.Top"/>, <see cref="ClothEdge.Bottom"/>,
/// <see cref="ClothEdge.Left"/> and <see cref="ClothEdge.Right"/> count. Each edge is its own length of rope with open
/// ends, so end it inside something, such as the bar a hammock is sewn to. Its texture runs around the rope across
/// (0, 1) and along it one unit for each turn's length.
/// </summary>
public readonly record struct ClothRope
{
    /// <summary>A rope along <paramref name="edges"/>, <paramref name="radius"/> metres thick, drawn with <paramref name="surface"/>.</summary>
    public ClothRope(ClothEdge edges, float radius, Surface surface)
    {
        if (!Numbers.IsAboveZero(radius))
        {
            throw new ArgumentOutOfRangeException(nameof(radius), radius, "A cloth rope's radius must be a finite number of metres above 0.");
        }

        Edges = edges;
        Radius = radius;
        Surface = surface;
    }

    /// <summary>The edges the rope runs along.</summary>
    public ClothEdge Edges { get; }

    /// <summary>How thick the rope is, from its middle to its outside, in metres.</summary>
    public float Radius { get; }

    /// <summary>What the rope is drawn with.</summary>
    public Surface Surface { get; }
}
