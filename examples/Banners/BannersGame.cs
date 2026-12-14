using System.Numerics;
using Super;
using Super.Physics;

namespace BannersExample;

/// <summary>
/// A village green on a gusty day. Six banners hang from a beam, one for each fabric, from silk on the left to
/// rubber on the right, so they show how each one moves in the same wind. Behind them a flag flies from a mast,
/// a sheet dries on a line pegged at its corners, and a standard bearer walks to and fro with a pennant.
/// W calms the wind and lets it blow again.
/// </summary>
public sealed class BannersGame(World world, Content content, Input input) : IGame
{
    private const float BeamHeight = 4.4f;
    private const float BannerGap = 2.4f;
    private const float WalkSpeed = 1.2f;
    private const float WalkReach = 5f;

    // A breeze from the left and behind, at about 7 metres a second, with strong gusts.
    private static readonly Wind Breeze = new(new Vector3(0.45f, 0f, 1f), Strength: 0.35f, Gustiness: 0.7f);

    private static readonly (Fabric Fabric, Vector3 Color)[] Rows =
    [
        (Fabric.Silk, new Vector3(0.75f, 0.12f, 0.16f)),
        (Fabric.Cotton, new Vector3(0.92f, 0.85f, 0.7f)),
        (Fabric.Wool, new Vector3(0.2f, 0.32f, 0.6f)),
        (Fabric.Canvas, new Vector3(0.55f, 0.5f, 0.32f)),
        (Fabric.Leather, new Vector3(0.38f, 0.22f, 0.12f)),
        (Fabric.Rubber, new Vector3(0.12f, 0.45f, 0.3f)),
    ];

    private ModelRef _cube;
    private Entity _wind;
    private Entity _bearer;
    private float _walked;
    private bool _calm;

    public IReadOnlyDictionary<string, InputScript> Scripts => new Dictionary<string, InputScript>
    {
        // Calms the wind, for a picture of the banners hanging still: --script calm
        ["calm"] = new InputScript().Press(Key.W),
    };

    public void Load()
    {
        _cube = content.Mesh(Shapes.Box(Vector3.One));
        Light();
        Ground();
        BannerRow();
        Mast(new Vector3(-4.5f, 0f, -7f));
        WashingLine(new Vector3(6.5f, 0f, 4.5f));
        _bearer = Bearer();
        _wind = world.Spawn(Breeze);
        world.Spawn(new Camera(new Vector3(-8.5f, 3.6f, 9.5f), new Vector3(0.5f, 2.6f, -2.5f), 0.9f));
    }

    public void Update(GameTime time)
    {
        if (input.Pressed(Key.W))
        {
            _calm = !_calm;
            world.Get<Wind>(_wind) = _calm ? Breeze with { Strength = 0f } : Breeze;
        }

        // The bearer walks along the green and back, carrying the pennant with them.
        _walked += WalkSpeed * time.TickSeconds;
        float along = WalkReach * MathF.Sin(_walked / WalkReach);
        world.Get<Transform>(_bearer).Position = new Vector3(along, 0f, 3f);
    }

    private void Light()
    {
        world.Spawn(
            new Sun(Direction: new Vector3(-0.6f, 1.4f, 1f), Color: new Vector3(3.4f, 3.1f, 2.7f)),
            new Shadows(Radius: 18f),
            new Sky(new SkySettings
            {
                Zenith = new Vector3(0.2f, 0.45f, 0.9f),
                Horizon = new Vector3(0.7f, 0.82f, 0.95f),
                Ground = new Vector3(0.3f, 0.4f, 0.3f),
                Brightness = 0.6f,
            }));
    }

    private void Ground()
    {
        var grass = content.Mesh(Shapes.Plane(new Vector2(60f, 60f)));
        world.Spawn(Transform.At(Vector3.Zero), new Model(grass, new Vector3(0.3f, 0.5f, 0.2f)));
    }

    /// <summary>A long beam on posts, with a banner of each fabric hanging between the posts.</summary>
    private void BannerRow()
    {
        float width = BannerGap * Rows.Length;
        Block(new Vector3(0f, BeamHeight, 0f), new Vector3(width + 0.4f, 0.14f, 0.14f), Wood);
        for (int i = 0; i <= Rows.Length; i++)
        {
            Post(new Vector3(-width / 2f + i * BannerGap, 0f, 0f), BeamHeight);
        }

        for (int i = 0; i < Rows.Length; i++)
        {
            var (fabric, color) = Rows[i];
            var top = new Vector3(-width / 2f + (i + 0.5f) * BannerGap, BeamHeight - 0.1f, 0f);
            world.Spawn(Transform.At(top), Cloth.Sheet(1.3f, 2.6f, fabric), Look(color));
        }
    }

    /// <summary>A tall mast with a flag sewn on along its left edge, turned so the wind runs along it.</summary>
    private void Mast(Vector3 foot)
    {
        const float height = 8f;
        const float flagWidth = 2.6f;
        Post(foot, height, 0.08f);
        var downwind = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -MathF.Atan2(Breeze.Direction.Z, Breeze.Direction.X));
        var middle = foot + new Vector3(0f, height - 0.15f, 0f) + Vector3.Transform(new Vector3(flagWidth / 2f, 0f, 0f), downwind);
        world.Spawn(
            new Transform(middle, downwind, Vector3.One),
            Cloth.Sheet(flagWidth, 1.6f, Fabric.Silk, ClothEdge.Left),
            Look(new Vector3(0.95f, 0.75f, 0.15f)));
    }

    /// <summary>Two posts with a line between them, and a sheet pegged to the line by its top corners.</summary>
    private void WashingLine(Vector3 middle)
    {
        const float span = 3.4f;
        const float height = 2.4f;
        Post(middle - new Vector3(span / 2f, 0f, 0f), height + 0.1f);
        Post(middle + new Vector3(span / 2f, 0f, 0f), height + 0.1f);
        Block(middle + new Vector3(0f, height, 0f), new Vector3(span, 0.02f, 0.02f), new Vector3(0.9f));
        world.Spawn(
            Transform.At(middle + new Vector3(0f, height - 0.02f, 0f)),
            Cloth.Sheet(span - 0.4f, 1.8f, Fabric.Cotton, ClothEdge.TopCorners),
            Look(new Vector3(0.95f, 0.95f, 0.98f)));
    }

    /// <summary>A pole that walks to and fro, with a pennant sewn on along its left edge as its child.</summary>
    private Entity Bearer()
    {
        const float height = 3.6f;
        var bearer = world.Spawn(Transform.At(new Vector3(0f, 0f, 3f)));
        var pole = Post(Vector3.Zero, height, 0.04f);
        world.Add(pole, new Parent(bearer));
        world.Spawn(
            Transform.At(new Vector3(0.8f, height - 0.1f, 0f)),
            new Parent(bearer),
            Cloth.Sheet(1.6f, 0.9f, Fabric.Wool, ClothEdge.Left),
            Look(new Vector3(0.5f, 0.15f, 0.55f)));
        return bearer;
    }

    private static readonly Vector3 Wood = new(0.35f, 0.24f, 0.15f);

    private static ClothLook Look(Vector3 color) => new(new Surface { Color = color, Roughness = 0.85f });

    private Entity Post(Vector3 foot, float height, float thickness = 0.12f) =>
        Block(foot + new Vector3(0f, height / 2f, 0f), new Vector3(thickness, height, thickness), Wood);

    private Entity Block(Vector3 middle, Vector3 size, Vector3 color) =>
        world.Spawn(new Transform(middle, Quaternion.Identity, size), new Model(_cube, color));
}
