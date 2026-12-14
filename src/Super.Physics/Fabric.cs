namespace Super.Physics;

/// <summary>How a <see cref="Cloth"/> resists bending.</summary>
public enum ClothBend
{
    /// <summary>Not at all: the sheet folds anywhere, like a chain mail of points.</summary>
    None = 0,

    /// <summary>By keeping each point's distance to the points two along, which is cheap and rounder.</summary>
    Distance = 1,

    /// <summary>
    /// By the angle between neighbouring triangles, which keeps sharp folds and creases and turns a fold pushed inside out
    /// back. Its bend compliance works on a different scale from <see cref="Distance"/>'s: start at about 3. Much
    /// stiffer, it can shake a sheet apart after a few seconds, even a still one, so try it on your sheet before you use
    /// it.
    /// </summary>
    Angle = 2,
}

/// <summary>How a <see cref="Cloth"/>'s points are tied to the pinned ones so a long sheet doesn't stretch under its own weight.</summary>
public enum ClothTethers
{
    /// <summary>No tethers: a long sheet sags and stretches.</summary>
    None = 0,

    /// <summary>Tethers measured in a straight line to the nearest pinned point.</summary>
    Straight = 1,

    /// <summary>Tethers measured along the cloth to the nearest pinned point, which lets it fold around things.</summary>
    AlongCloth = 2,
}

/// <summary>
/// What a <see cref="Cloth"/> is made of: how heavy, stiff and springy it is and how the air pushes it. Start from a
/// preset such as <see cref="Cotton"/> and change what you need with <c>with</c>, such as
/// <c>Fabric.Silk with { Drag = 2f }</c>. Compliances are how far the cloth gives under a pull: 0 doesn't give at all,
/// and each step of ten above that is about ten times softer.
/// </summary>
public sealed record Fabric
{
    /// <summary>Thin and light, flowing in the faintest breeze.</summary>
    public static Fabric Silk { get; } = new() { MassPerSquareMetre = 0.08f, BendCompliance = 0.1f, Drag = 1.2f, Lift = 1f, LinearDamping = 0.05f };

    /// <summary>A light everyday cloth, such as a shirt or a banner. The default.</summary>
    public static Fabric Cotton { get; } = new();

    /// <summary>Heavier and softer than cotton, hanging in deep folds.</summary>
    public static Fabric Wool { get; } = new() { MassPerSquareMetre = 0.5f, BendCompliance = 0.01f, Drag = 0.8f, LinearDamping = 0.2f };

    /// <summary>Heavy and stiff, such as a sail or a tent, holding wide curves.</summary>
    public static Fabric Canvas { get; } = new() { MassPerSquareMetre = 0.6f, BendCompliance = 1e-4f, Drag = 1f };

    /// <summary>Thick and stiff, swinging slowly and barely folding.</summary>
    public static Fabric Leather { get; } = new() { MassPerSquareMetre = 1.2f, BendCompliance = 1e-5f, Drag = 0.6f, Lift = 0.3f, LinearDamping = 0.3f, Thickness = 0.01f };

    /// <summary>Heavy and stretchy, bouncing as it hangs.</summary>
    public static Fabric Rubber { get; } = new() { MassPerSquareMetre = 1.5f, Compliance = 1e-3f, ShearCompliance = 1e-3f, BendCompliance = 1e-3f, Tethers = ClothTethers.None, Drag = 0.4f, Restitution = 0.5f };

    /// <summary>How heavy a square metre of the cloth is, in kilograms. Above 0.</summary>
    public float MassPerSquareMetre { get; init; } = 0.2f;

    /// <summary>How far the cloth gives when pulled along its weave. 0 or more; 0 doesn't stretch.</summary>
    public float Compliance { get; init; }

    /// <summary>How far the cloth gives when pulled across its weave, from corner to corner. 0 or more.</summary>
    public float ShearCompliance { get; init; }

    /// <summary>How far the cloth gives when bent. 0 or more; higher folds more easily.</summary>
    public float BendCompliance { get; init; } = 1e-3f;

    /// <summary>
    /// How the cloth resists bending. <see cref="ClothBend.Distance"/> by default, which stays steady;
    /// <see cref="ClothBend.Angle"/> keeps creases and keeps folds from turning inside out, but needs a softer
    /// <see cref="BendCompliance"/>, about 3, or it can shake the sheet apart.
    /// </summary>
    public ClothBend Bend { get; init; } = ClothBend.Distance;

    /// <summary>How the points are tied to the pinned ones.</summary>
    public ClothTethers Tethers { get; init; } = ClothTethers.AlongCloth;

    /// <summary>How far a tether lets a point go, as a share of its length at rest: 1 or more, and 1 is taut.</summary>
    public float TetherSlack { get; init; } = 1f;

    /// <summary>How many times each step works the constraints. 1 or more; more is stiffer and costs more.</summary>
    public int Iterations { get; init; } = 8;

    /// <summary>How fast the points slow down by themselves, a share a second. 0 or more.</summary>
    public float LinearDamping { get; init; } = 0.1f;

    /// <summary>The fastest a point can move, in metres a second. Above 0.</summary>
    public float MaxSpeed { get; init; } = 500f;

    /// <summary>How much the cloth bounces off what it hits, from 0 to 1.</summary>
    public float Restitution { get; init; }

    /// <summary>How much the cloth grips what it slides over. 0 or more.</summary>
    public float Friction { get; init; } = 0.2f;

    /// <summary>How much of the world's gravity pulls the cloth: 1 is all of it, 0 floats. Any finite number.</summary>
    public float GravityFactor { get; init; } = 1f;

    /// <summary>How thick the cloth is in metres, how far its points keep from what they touch. 0 or more.</summary>
    public float Thickness { get; init; } = 0.005f;

    /// <summary>Whether cloth that has stopped moving goes to sleep and costs nothing until something wakes it.</summary>
    public bool AllowSleeping { get; init; } = true;

    /// <summary>
    /// How hard the air pushes on the cloth: in a wind, and to slow it down as it swings through still air. 0 or more;
    /// 0 ignores the air, 1 is about a flat sheet's.
    /// </summary>
    public float Drag { get; init; } = 1f;

    /// <summary>
    /// How hard the air lifts the cloth across its path when it meets the cloth at a slant, as it lifts a kite or a
    /// wing. 0 or more; 0 leaves only <see cref="Drag"/>, and lighter, smoother fabrics lift more, so they billow.
    /// </summary>
    public float Lift { get; init; } = 0.5f;
}
