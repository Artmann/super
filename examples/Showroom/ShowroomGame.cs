using System.Numerics;
using Rendition;
using Super;

namespace Showroom;

/// <summary>
/// A bright car showroom, to show off the physically based look: white stucco walls, dark granite pillars, a polished stone
/// floor in a grey chequer that mirrors the room, frosted windows down one side with the afternoon sun coming through,
/// and a ceiling of downlights and a glowing strip. A car turns slowly on a turntable in the middle, opening its doors, boot, bonnet and roof in turn, and
/// the camera drifts round it. Where things stand is in <see cref="Plan"/>.
/// </summary>
public sealed class ShowroomGame(World world, Content content) : IGame
{
    private const string Car = "concept-car/concept-car.glb";
    private const float TurnSpeed = 0.12f; // Radians a second.
    private const float OrbitSpeed = 0.035f;
    private const float StartAngle = 0.65f;
    private const float FirstOpening = 2f; // Seconds in that the first part starts to open.
    private const float PartSeconds = 13f; // Each clip takes 12 s, and the car rests for one in between.

    // Drifting slowly round the turntable at about eye height, looking at the middle of the car: 7.4 m out and 0.9 m above it.
    private readonly OrbitCamera _orbit = new() { Pitch = MathF.Atan2(0.9f, 7.4f), Distance = MathF.Sqrt(7.4f * 7.4f + 0.9f * 0.9f), FieldOfView = 0.72f };
    private Entity _heroCar;
    private Animator _car = null!;
    private int _slot = -1;

    private enum CarState { Parked }

    // In the order they open, named as the car's clips are.
    private enum CarPart { LeftDoor, Boot, RightDoor, Bonnet, Roof }

    public void Load()
    {
        new Hall(world, content).Build();
        Lighting();
        Downlights();
        world.Spawn(Finish());
        Turntable();

        // Each of the car's clips opens one part and shuts it again; in between it rests in Parked, a still clip of it shut.
        var rig = content.Rig(Car);
        var controller = new AnimationController<CarState, CarPart>(rig).State(CarState.Parked, rig.Clip("Parked"));
        foreach (var part in Enum.GetValues<CarPart>())
        {
            controller.Action(part, rig.Clip(part.ToString()), fadeSeconds: 0.3f);
        }
        _car = controller.Start(CarState.Parked);

        _heroCar = world.Spawn(CarOnTurntable(0f), new Animated(_car));
        Orbit(0f);
        world.Spawn(new OnRig(_orbit));
    }

    public void Update(GameTime time)
    {
        float seconds = time.Tick / (float)time.TicksPerSecond;
        world.Get<Transform>(_heroCar) = CarOnTurntable(seconds);
        Orbit(seconds);
        OpenNextPart(seconds);
    }

    // The parts open one after another, each clip in its own slot of the clock, so a shot at a given tick always
    // catches the car the same way.
    private void OpenNextPart(float seconds)
    {
        int slot = (int)MathF.Floor((seconds - FirstOpening) / PartSeconds);
        if (slot < 0 || slot == _slot)
        {
            return;
        }

        _slot = slot;
        var parts = Enum.GetValues<CarPart>();
        _car.Moves.Play(parts[slot % parts.Length]);
    }

    private void Lighting()
    {
        // The afternoon sun, low in the west, through the windows.
        world.Spawn(
            new Sun(Vector3.Normalize(new Vector3(-1f, 0.62f, 0.28f)), new Vector3(7.5f, 6.9f, 6f), CastsShadows: true),
            new Sky(new SkySettings
            {
                Zenith = new Vector3(0.32f, 0.5f, 0.85f),
                Horizon = new Vector3(0.85f, 0.88f, 0.9f),
                Ground = new Vector3(0.35f, 0.34f, 0.3f),
                Brightness = 1f,
                Turbidity = 2.5f,
            }),
            new Shadows(14f, Cascades: 2, SunSize: 0.015f),
            new AmbientOcclusion(0.9f, 1f),
            new MirrorPlane(0f));

        // The hall is baked, so its light is clean and soft; the turning car takes its light from the bake's probes. The
        // box reaches a probe spacing under the floor so the car stands in the bake's light, not the fade at its edge.
        var min = new Vector3(-Plan.HalfWidth - 0.2f, -1.4f, -Plan.HalfDepth - 0.2f);
        var max = new Vector3(Plan.HalfWidth + 0.2f, Plan.CeilingHeight + 0.4f, Plan.HalfDepth + 0.2f);
        world.Spawn(new LightProbes(min, max, 1.2f), new BakedLighting("showroom", min, max, 1.2f, TexelsPerMetre: 32));
        world.Spawn(Transform.At(new Vector3(0f, 1.6f, 0f)), new ReflectionCapture(
            new Vector3(-Plan.HalfWidth, -1.6f, -Plan.HalfDepth),
            new Vector3(Plan.HalfWidth, Plan.CeilingHeight - 1.6f, Plan.HalfDepth)));
    }

    // The turntable: a dark grey rubber top in a brushed steel rim, 20 cm high. It's the same all the way round, so it
    // can stand still and be baked while the car turns on it.
    private void Turntable()
    {
        // The rubber is Poly Haven's, 2 m across. The steel's grain runs round the rim, because a cylinder's
        // textures wrap round its side.
        var disc = Hall.Textured(content, "turntable", 2f);
        var rim = new Surface
        {
            Color = new Vector3(0.62f),
            Metallic = 1f,
            Roughness = 1f,
            NormalTexture = content.Texture("textures/steel-normal.jpg"),
            SurfaceTexture = content.Texture("textures/steel-surface.png"),
            TileWidth = 0.5f,
        };
        float rimRadius = Plan.TurntableRadius + 0.04f;
        world.Spawn(Transform.At(new Vector3(0f, Plan.TurntableHeight / 2f, 0f)),
            new Model(content.Mesh(Shapes.Cylinder(rimRadius, rimRadius, Plan.TurntableHeight, 128, rim), isStatic: true)), new Static());
        world.Spawn(Transform.At(new Vector3(0f, Plan.TurntableHeight + 0.002f, 0f)),
            new Model(content.Mesh(Shapes.Cylinder(Plan.TurntableRadius, Plan.TurntableRadius, 0.004f, 128, disc), isStatic: true)), new Static());
    }

    private static Transform CarOnTurntable(float seconds) =>
        new(new Vector3(0f, Plan.TurntableHeight + 0.004f, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, -seconds * TurnSpeed), Vector3.One);

    private void Orbit(float seconds)
    {
        // The orbit's yaw counts from +z towards +x, and the showroom's angle from +x towards +z.
        _orbit.Yaw = MathF.PI / 2f - (StartAngle + seconds * OrbitSpeed);
        _orbit.Update(new Vector3(0f, 0.55f, 0f));
    }

    /// <summary>
    /// A warm white spot light under each downlight, pointing straight down. The ones over the car stay live, so they
    /// shine on the paint and the turning car casts their shadows. The rest are only in the bake: the walls and floor
    /// look the same, and there are far too many of them to share the bake's four shadow channels.
    /// </summary>
    private void Downlights()
    {
        var color = new Vector3(30f, 27.5f, 24f);
        foreach (var spot in Plan.Downlights)
        {
            var at = new Vector3(spot.X, Plan.CeilingHeight - 0.03f, spot.Y);
            bool overTheCar = Plan.OverTheCar(spot);
            world.Spawn(new SpotLight(at, -Vector3.UnitY, color, 9f)
            {
                InnerAngle = 0.35f,
                OuterAngle = 0.75f,
                Radius = 0.08f,
                Shadows = overTheCar,
                Mode = overTheCar ? LightMode.Mixed : LightMode.Baked,
            });
        }
    }

    private static Finish Finish() =>
        new(new PostSettings
        {
            AutoExposure = true,
            Exposure = 1.4f,
            Contrast = 0.1f,
            Vignette = 0.2f,
            Bloom = 0.05f,
            Sharpen = 0.25f,
        });
}
