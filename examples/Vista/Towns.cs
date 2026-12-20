using System.Numerics;
using Rendition;
using Super;

namespace Vista;

/// <summary>
/// The towns on the horizon. Each is a few hundred draws up close: every house is its walls, a roof and a chimney, and
/// every tree a trunk and a crown. From far away a town is one merged mesh instead, and the two swap over
/// <see cref="Swap"/>, measured from the town's middle so the whole town changes together.
/// </summary>
internal sealed class Towns
{
    /// <summary>How many towns stand round the field.</summary>
    public const int Count = 10;

    /// <summary>How far from the middle of the field each town stands, in metres.</summary>
    public const float Ring = 520f;

    /// <summary>The distances from the camera to a town's middle over which its parts give way to its stand-in.</summary>
    public static readonly DistanceFade Swap = new(230f, 290f);

    private const int Houses = 90;
    private const int Trees = 60;
    private const float Radius = 60f;

    private static readonly Vector3[] Walls =
    [
        new(0.86f, 0.82f, 0.74f), new(0.78f, 0.7f, 0.58f), new(0.9f, 0.88f, 0.84f), new(0.72f, 0.62f, 0.5f),
    ];

    private static readonly Vector3[] Roofs =
    [
        new(0.6f, 0.22f, 0.14f), new(0.45f, 0.27f, 0.18f), new(0.32f, 0.32f, 0.36f), new(0.55f, 0.36f, 0.2f),
    ];

    private readonly ModelRef _box;
    private readonly ModelRef _roof;
    private readonly ModelRef _trunk;
    private readonly ModelRef _crown;

    /// <summary>How many models the towns' parts are, all together.</summary>
    public int Parts { get; private set; }

    public Towns(World world, Content content, RandomStream random)
    {
        var matte = new Surface { Color = Vector3.One, Roughness = 0.8f };
        _box = content.Mesh(Shapes.Box(Vector3.One, matte));
        _roof = content.Mesh(Shapes.Flat(Shapes.Cone(0.5f, 1f, segments: 4, surface: matte)));
        _trunk = content.Mesh(Shapes.Cylinder(0.5f, 0.5f, 1f, segments: 8, surface: matte));
        _crown = content.Mesh(Shapes.Sphere(0.5f, segments: 24, rings: 12, surface: matte));
        for (int i = 0; i < Count; i++)
        {
            Build(world, content, random, Middle(i));
        }
    }

    /// <summary>Where town <paramref name="index"/> stands.</summary>
    public static Vector3 Middle(int index)
    {
        float angle = index * MathF.Tau / Count;
        return new Vector3(MathF.Sin(angle) * Ring, 0f, -MathF.Cos(angle) * Ring);
    }

    private void Build(World world, Content content, RandomStream random, Vector3 middle)
    {
        var parts = new List<MergedPart>();
        for (int i = 0; i < Houses; i++)
        {
            House(parts, random, middle + Scatter(random));
        }

        for (int i = 0; i < Trees; i++)
        {
            Tree(parts, random, middle + Scatter(random));
        }

        // A tower in the middle, so each town has a skyline.
        parts.Add(new MergedPart(_trunk, new Transform(middle + new Vector3(0f, 9f, 0f), Quaternion.Identity, new Vector3(6f, 18f, 6f)), Walls[2]));
        parts.Add(new MergedPart(_roof, new Transform(middle + new Vector3(0f, 21f, 0f), Quaternion.Identity, new Vector3(9f, 6f, 9f)), Roofs[0]));

        // Up close, every part is its own model, and it gives way to the stand-in past the swap.
        var givesWay = new VisibilityRange { GivesWay = Swap, SwapFrom = middle };
        foreach (var part in parts)
        {
            world.Spawn(part.Transform, new Model(part.Model, part.Tint, Range: givesWay));
        }

        // From far away, the same parts joined into one mesh, thinned, with one material.
        var merged = content.Models.Merged(parts, new MergeOptions { Divisions = 6 });
        world.Spawn(Transform.Identity, new Model(merged, Range: new VisibilityRange { StandsIn = Swap, SwapFrom = middle }));
        Parts += parts.Count;
    }

    private void House(List<MergedPart> parts, RandomStream random, Vector3 at)
    {
        float width = random.Between(5f, 8f);
        float height = random.Between(3f, 5.5f);
        float roofHeight = random.Between(2f, 3.5f);
        float yaw = random.Angle();
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        parts.Add(new MergedPart(_box, new Transform(at + new Vector3(0f, height / 2f, 0f), turn, new Vector3(width, height, width)), random.Pick(Walls)));

        // The pyramid's corners are on its axes, so it's turned an eighth to sit square on the walls.
        var roofTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw + MathF.PI / 4f);
        float span = width * 1.2f * MathF.Sqrt(2f);
        parts.Add(new MergedPart(_roof, new Transform(at + new Vector3(0f, height + roofHeight / 2f, 0f), roofTurn, new Vector3(span, roofHeight, span)), random.Pick(Roofs)));

        var chimney = at + Vector3.Transform(new Vector3(width * 0.25f, height + roofHeight * 0.6f, 0f), turn);
        parts.Add(new MergedPart(_box, new Transform(chimney, turn, new Vector3(0.8f, roofHeight, 0.8f)), Roofs[2]));
    }

    private void Tree(List<MergedPart> parts, RandomStream random, Vector3 at)
    {
        float height = random.Between(5f, 9f);
        float crown = random.Between(3.5f, 6f);
        var green = new Vector3(random.Between(0.12f, 0.22f), random.Between(0.36f, 0.5f), random.Between(0.1f, 0.18f));
        parts.Add(new MergedPart(_trunk, new Transform(at + new Vector3(0f, height / 2f, 0f), Quaternion.Identity, new Vector3(0.6f, height, 0.6f)), new Vector3(0.3f, 0.2f, 0.12f)));
        parts.Add(new MergedPart(_crown, new Transform(at + new Vector3(0f, height + crown * 0.3f, 0f), Quaternion.Identity, new Vector3(crown, crown * 1.1f, crown)), green));
    }

    private static Vector3 Scatter(RandomStream random)
    {
        var spot = random.InsideCircle(Radius);
        return new Vector3(spot.X, 0f, spot.Y);
    }
}
