using System.Numerics;
using Rendition;
using Super;
using Super.Physics;
using Super.Ui;

namespace BannersExample;

/// <summary>What a solid model is called when you look at it.</summary>
internal readonly record struct Named(string Name);

/// <summary>
/// Three things made of cloth in a closed, light grey room lit from the ceiling, each hung a different way, in a gusty breeze.
/// On the left a galvanised drying rack holds a towel pegged along its top and a linen sheet pegged by its corners.
/// In the middle a torn wine-red banner hangs from three rings on the arm of a carved wooden post.
/// On the right a canvas hammock, sewn on at both ends to two spreader bars and roped down its sides, sags in the middle.
/// Wooden stairs climb the right wall to a landing. You walk round in first person, up the stairs too, and throw tennis
/// balls, two sliders set the wind's strength and direction, and C calms it and lets it blow again.
/// Everything you walk into and look at is solid in its model's own shape, cooked beside the model.
/// </summary>
public sealed class BannersGame(World world, Content content, Physics physics, Input input) : IGame
{
    private static readonly Vector3 RackFoot = new(-3.4f, 0f, 0f);
    private static readonly Vector3 PostFoot = new(-0.9f, 0f, 0f);
    private static readonly Vector3 HammockMiddle = new(3.4f, 0f, 0f);
    private static readonly Vector3 StairsFoot = new(5.92f, 0f, 3.9f);

    // The models' own shapes are on a layer of their own, which the cloth passes: it has simpler shapes to hang on.
    internal const uint ModelLayer = 1u << 3;
    private const uint ClothLayers = Physics.AllLayers & ~ModelLayer;

    // The room: wide enough for the three pieces with space round them, deep enough to hold the camera, and high
    // enough for the banner post. Its back wall starts behind the pieces, and its walls, floor and ceiling are 0.3 m thick.
    private static readonly Vector3 RoomSize = new(13f, 4.4f, 12f);
    private const float RoomBack = -3f;
    private const float Slab = 0.3f;

    // The rack's two top rails and the hammock's spreader bars, from the art scripts.
    private const float RailHeight = 1.72f;
    private const float RailHalfLength = 0.92f;
    private const float RailRadius = 0.017f;
    private const float RailGap = 0.14f;
    private const float BarX = 1.12f;
    private const float BarHeight = 1.2f;

    // The banner post's arm, and the middle of its three rings.
    private const float ArmHeight = 3.1f;
    private const float RingX = 0.98f;

    // The banner's width, the length of its sides, and how much further down its middle reaches. art/paint.py paints to these.
    private const float BannerWidth = 1f;
    private const float BannerSide = 1.5f;
    private const float BannerPoint = 0.45f;

    // A third more cloth across than between the outer rings, so it scallops between them: 26 cells, an even count, so
    // a point sits at the tip and one under the middle ring.
    private const float BannerGather = 0.3f;
    // Cloth slides on a static body with no friction of its own, as the two frictions are multiplied.
    private static readonly Body Grippy = Body.Static.WithSurface(friction: 1f, bounciness: 0f);

    private WindControls _wind = null!;
    private Player _player = null!;

    public IReadOnlyDictionary<string, InputScript> Scripts => new Dictionary<string, InputScript>
    {
        // Calms the wind, for a picture of the cloth hanging still: --script calm
        ["calm"] = new InputScript().Press(Key.C),

        // Takes the mouse, then throws four balls at the banner, the last just before a 300-tick screenshot: --script throw
        ["throw"] = new InputScript().Wait(250).Click(new Vector2(640f, 400f)).Wait(20)
            .Hold(MouseButton.Left).Release(MouseButton.Left).Wait(8)
            .Hold(MouseButton.Left).Release(MouseButton.Left).Wait(8)
            .Hold(MouseButton.Left).Release(MouseButton.Left).Wait(8)
            .Hold(MouseButton.Left).Release(MouseButton.Left),

        // Walks right and up the stairs to the landing: --script climb
        ["climb"] = new InputScript().Hold(Key.D).Wait(47).Release(Key.D).Hold(Key.W).Wait(43).Release(Key.W),
    };

    /// <summary>The wind's two sliders, in a small panel in the top left corner, and what you look at at the bottom.</summary>
    public UiView? Ui => new ZStack { _wind.Panel(), _player.LookingAt() };

    public void Load()
    {
        Light();
        Rack();
        BannerPost();
        Hammock();
        Solid("Stairs", "stairs", StairsFoot);
        _wind = new WindControls(world);
        _player = new Player(world, physics, input, content, new Vector3(0.3f, 0f, 5.8f));
    }

    public void Update(GameTime time)
    {
        _player.Update(time);
        if (input.Pressed(Key.C))
        {
            _wind.ToggleCalm();
        }
    }

    /// <summary>
    /// A closed room in very light grey, lit from the ceiling: a big soft lamp over each piece, a little in front of it,
    /// so it lights the cloth's faces and its shadow falls back onto the floor. The pale walls bounce the light round, so
    /// the shade is soft and the room needs no sky; the faint one here only stands in for light the probes don't catch.
    /// </summary>
    private void Light()
    {
        var plaster = new Surface { Color = new Vector3(0.82f, 0.82f, 0.8f), Roughness = 0.95f };
        var floor = content.Mesh(Shapes.Box(new Vector3(RoomSize.X, Slab, RoomSize.Z), plaster with { Color = new Vector3(0.62f, 0.62f, 0.6f), Roughness = 0.8f }), isStatic: true);
        var side = content.Mesh(Shapes.Box(new Vector3(Slab, RoomSize.Y, RoomSize.Z), plaster), isStatic: true);
        var end = content.Mesh(Shapes.Box(new Vector3(RoomSize.X, RoomSize.Y, Slab), plaster), isStatic: true);
        var ceiling = content.Mesh(Shapes.Box(new Vector3(RoomSize.X, Slab, RoomSize.Z), plaster with { Color = new Vector3(0.88f, 0.88f, 0.87f) }), isStatic: true);
        float middleZ = RoomBack + (RoomSize.Z / 2f);
        world.Spawn(Transform.At(new Vector3(0f, -Slab / 2f, middleZ)), new Model(floor), Collider.Box(new Vector3(RoomSize.X, Slab, RoomSize.Z)), Grippy);
        // The walls and ceiling are solid too, so you can't walk out and thrown balls bounce back into the room.
        var sideBox = Collider.Box(new Vector3(Slab, RoomSize.Y, RoomSize.Z));
        var endBox = Collider.Box(new Vector3(RoomSize.X, RoomSize.Y, Slab));
        world.Spawn(Transform.At(new Vector3(0f, RoomSize.Y + (Slab / 2f), middleZ)), new Model(ceiling), Collider.Box(new Vector3(RoomSize.X, Slab, RoomSize.Z)), Body.Static);
        world.Spawn(Transform.At(new Vector3((-RoomSize.X - Slab) / 2f, RoomSize.Y / 2f, middleZ)), new Model(side), sideBox, Body.Static);
        world.Spawn(Transform.At(new Vector3((RoomSize.X + Slab) / 2f, RoomSize.Y / 2f, middleZ)), new Model(side), sideBox, Body.Static);
        world.Spawn(Transform.At(new Vector3(0f, RoomSize.Y / 2f, RoomBack - (Slab / 2f))), new Model(end), endBox, Body.Static);
        world.Spawn(Transform.At(new Vector3(0f, RoomSize.Y / 2f, RoomBack + RoomSize.Z + (Slab / 2f))), new Model(end), endBox, Body.Static);

        foreach (var piece in new[] { RackFoot, PostFoot + new Vector3(RingX, 0f, 0f), HammockMiddle })
        {
            world.Spawn(new PointLight(piece + new Vector3(0f, RoomSize.Y - 0.3f, 1.4f), new Vector3(16f, 15f, 13.5f), 14f) { Radius = 0.25f });
        }

        world.Spawn(
            new Sky(new SkySettings
            {
                Zenith = new Vector3(0.5f, 0.5f, 0.5f),
                Horizon = new Vector3(0.5f, 0.5f, 0.5f),
                Ground = new Vector3(0.5f, 0.5f, 0.5f),
                Brightness = 0.05f,
            }),
            new AmbientOcclusion(1.2f, 1f, Direct: 0.3f),
            new LightProbes(new Vector3(-RoomSize.X / 2f, 0f, RoomBack), new Vector3(RoomSize.X / 2f, RoomSize.Y, RoomBack + RoomSize.Z), 0.75f),
            new Finish(new PostSettings { Contrast = 0.08f, Vignette = 0.15f }));
    }

    /// <summary>Spawns a model that is solid in its own shape, and called <paramref name="name"/> when you look at it.</summary>
    private void Solid(string name, string model, Vector3 at)
    {
        string file = $"models/{model}.glb";
        world.Spawn(
            Transform.At(at),
            new Model(content.Model(file)),
            Collider.Model(content.Models.Collision(file), ModelLayer),
            Body.Static,
            new Named(name));
    }

    /// <summary>
    /// The drying rack, with a towel pegged along its top to the left half of its back rail and a sheet pegged by its
    /// corners to the front rail on the right. Each rail is a capsule lying along X, so the cloth rests against it.
    /// </summary>
    private void Rack()
    {
        Solid("Drying rack", "rack", RackFoot);
        var lying = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f);
        foreach (float side in new[] { -RailGap / 2f, RailGap / 2f })
        {
            world.Spawn(
                new Transform(RackFoot + new Vector3(0f, RailHeight, side), lying, Vector3.One),
                Collider.Capsule(2f * RailHalfLength, RailRadius, new Vector3(0f, -RailHalfLength, 0f)),
                Grippy);
        }

        // The towel is pegged along its top to the back rail and hangs in one layer. Thrown over both rails it hung in
        // two layers a rail gap apart, and a ball pushed the front one through the back one: cloth doesn't collide with
        // itself. It bends by angle, so a ball near its edge can't leave a fold turned inside out.
        const float towelLength = 0.7f;
        var towel = Fabric.Cotton with { MassPerSquareMetre = 2f, Bend = ClothBend.Angle, BendCompliance = 3f, Friction = 1f, Drag = 0.15f, Lift = 0.05f };
        world.Spawn(
            Transform.At(RackFoot + new Vector3(-0.45f, RailHeight, (-RailGap / 2f) - RailRadius - 0.008f)),
            Cloth.Sheet(0.6f, towelLength, towel, ClothEdge.Top).CollidingWith(ClothLayers),
            Woven("towel") with { Thickness = 0.008f });

        world.Spawn(
            Transform.At(RackFoot + new Vector3(0.45f, RailHeight - RailRadius - 0.008f, RailGap / 2f)),
            Cloth.Sheet(0.8f, 1.2f, Fabric.Cotton with { MassPerSquareMetre = 0.3f }, ClothEdge.TopCorners).CollidingWith(ClothLayers),
            Woven("sheet"));
    }

    /// <summary>
    /// The wooden post, with a thick wool banner hung from three rings on its arm, at its two top corners and the middle.
    /// It has more cloth across than between the rings, so its top scallops between them; holes and tears are cut out
    /// where its painted colour is clear.
    /// Its bottom comes to a point in the middle, so it has an even number of columns to put a corner at the tip.
    /// It bends by angle, not distance, so a ball near its edge can't leave one of its folds turned inside out.
    /// </summary>
    private void BannerPost()
    {
        Solid("Banner post", "banner-post", PostFoot);
        world.Spawn(Transform.At(PostFoot), Collider.Box(new Vector3(0.21f, 3.4f, 0.21f), new Vector3(0f, 1.7f, 0f)), Body.Static);
        world.Spawn(
            Transform.At(PostFoot + new Vector3(RingX, ArmHeight - 0.11f, 0f)),
            Cloth.Sheet(BannerWidth, BannerSide, Fabric.Wool with { Bend = ClothBend.Angle, BendCompliance = 3f }, ClothEdge.TopCorners | ClothEdge.TopMiddle, 20f).Pointed(BannerPoint).Gathered(BannerGather).CollidingWith(ClothLayers),
            Painted("banner") with { Thickness = 0.016f });
    }

    /// <summary>
    /// The hammock's frame, with a canvas sheet sewn on at both ends to its spreader bars.
    /// The sheet runs from bar to bar with its face up, and is gathered a little so there's more canvas than the bars are
    /// apart, which makes it sag in the middle. Its long sides are free.
    /// A rope runs down each long side from bar to bar, drawn round the edge so it moves with the canvas.
    /// </summary>
    private void Hammock()
    {
        Solid("Hammock", "hammock", HammockMiddle);
        foreach (float postX in new[] { -1.65f, 1.65f })
        {
            world.Spawn(Transform.At(HammockMiddle + new Vector3(postX, 0f, 0f)), Collider.Capsule(2.05f, 0.11f), Body.Static);
        }

        // Turned face up, so the sheet's width runs along X from bar to bar and its height runs across.
        var lying = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2f);
        var canvas = Fabric.Canvas with { Tethers = ClothTethers.None, MassPerSquareMetre = 1f };
        world.Spawn(
            new Transform(HammockMiddle + new Vector3(0f, BarHeight, -0.475f), lying, Vector3.One),
            Cloth.Sheet(2f * BarX, 0.95f, canvas, ClothEdge.Left | ClothEdge.Right).Gathered(0.05f).CollidingWith(ClothLayers),
            Painted("hammock") with { Thickness = 0.006f, Rope = new ClothRope(ClothEdge.Top | ClothEdge.Bottom, 0.016f, Rope) });
    }

    /// <summary>The same twisted rope as on the hammock's posts.</summary>
    private static readonly Surface Rope = new() { Color = new Vector3(0.6f, 0.37f, 0.13f), Roughness = 0.9f };

    /// <summary>A fabric with a woven colour and normal texture, such as the towel's terry cloth.</summary>
    private ClothLook Woven(string name) => new(new Surface
    {
        Color = Vector3.One,
        Roughness = 0.95f,
        ColorTexture = content.Texture($"textures/{name}-color.png"),
        NormalTexture = content.Texture($"textures/{name}-normal.png"),
    });

    /// <summary>
    /// A painted fabric: a colour texture and a surface texture that span the whole sheet. The surface texture holds
    /// the metalness of the gold thread and the roughness, which is higher where the cloth is worn. Where the colour's
    /// alpha is clear the cloth is torn, and the dithered surface cuts it out.
    /// </summary>
    private ClothLook Painted(string name) => new(new Surface
    {
        Color = Vector3.One,
        Roughness = 1f,
        Metallic = 1f,
        ColorTexture = content.Texture($"textures/{name}-color.png"),
        SurfaceTexture = content.Texture($"textures/{name}-surface.png"),
        Features = SurfaceFeatures.Dithered,
    });
}
