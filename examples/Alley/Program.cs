using System.Numerics;
using Super;
using Super.Physics;

if (args.Contains("--mirrors"))
{
    Game.Run<MirrorRoom>(new GameOptions { Title = "Alley lighting study" });
    return;
}

bool large = Environment.GetEnvironmentVariable("ALLEY_4K") == "1";
Game.Run<AlleyGame>(new GameOptions
{
    Title = "Alley",
    Width = large ? 3840 : 1600,
    Height = large ? 2160 : 900,
    Graphics = large ? new Graphics() : new Graphics
    {
        // The narrow opening above the roofs shows little sky. Keep the local haze.
        Atmosphere = { VolumetricClouds = false, CloudShadows = false, VolumetricFogCellSize = 12, VolumetricFogSlices = 48 },
        Lighting = { ProbeQuality = ProbeQuality.Low, OcclusionResolution = OcclusionResolution.Half },
        Surfaces = { HeightMaps = false },
        Shadowing = { ShadowResolution = 1024, ShadowCascades = 1 },
        Drawing = { MeshDetail = .55f },
        Screen = { RenderScale = .75f },
    },
},
    services => services.AddSuperPhysics());

public sealed class AlleyGame(World world, Content content, Input input, Graphics graphics) : IGame
{
    private readonly record struct Rotor(float Speed);
    private Entity _camera;
    private bool _moving;
    private float _push;
    public IReadOnlyDictionary<string, InputScript> Scripts => new Dictionary<string, InputScript>
    {
        ["push"] = new InputScript().Press(Key.P),
    };

    public void Load()
    {
        graphics.Lighting.RayReflections = Environment.GetEnvironmentVariable("ALLEY_RAYS") switch
        {
            "1" => true,
            "0" => false,
            _ => graphics.Lighting.RayReflections,
        };
        // Keep the cheaper profile on probes and the planar street mirror.
        graphics.Lighting.Reflections &= FullDetail || graphics.Lighting.RayReflections || Environment.GetEnvironmentVariable("ALLEY_SSR") == "1";
        world.Spawn(new Transform(Vector3.Zero, Quaternion.Identity, Vector3.One),
            new Model(content.Model("alley.glb")));

        // Match the 35 mm Blender camera after glTF converts +Y forward to -Z.
        _camera = world.Spawn(View(0f));
        var fan = new Model(content.Model("impeller.glb"));
        world.Spawn(Transform.At(Street(new(1.227f, 5.812f, .646f))), fan, new Rotor(.84f));
        float scale = .201f / .352f;
        world.Spawn(new Transform(Street(new(1.3235f, 4.747f, 2.38f)), Quaternion.Identity,
            new Vector3(1f, scale, scale)), fan, new Rotor(1.14f));
        SetAtmosphere();
        SpawnLights();
        SpawnWeather();
        HangCurtains();
    }

    private void SetAtmosphere()
    {
        world.Spawn(
            new Sun(Vector3.Normalize(new Vector3(-0.24f, 1f, 0.46f)), new Vector3(0.105f, 0.205f, 0.46f), CastsShadows: true),
            new Sky(new SkySettings
            {
                Zenith = new Vector3(0.09f, 0.16f, 0.38f),
                Horizon = new Vector3(0.17f, 0.22f, 0.36f),
                Ground = new Vector3(0.06f, 0.045f, 0.08f),
                Brightness = 0.23f,
                Turbidity = 2.5f,
                Fog = new FogSettings(Density: 0.0036f, Height: 0f, Falloff: 0.12f, SunScatter: 0.1f),
            }),
            new Shadows(36f, Cascades: 2, SunSize: 0.03f),
            new AmbientOcclusion(1.12f, 0.8f),
            new MirrorPlane(0f),
            new Puddles(-0.0016f, Band: 0.009f) { Rain = 0.85f });
        world.Spawn(new Finish(new PostSettings
        {
            // Hold the near neon tubes and the izakaya lantern in focus together.
            Lens = new LensSettings { FocusDistance = 5.1f, Aperture = 2.45f, FocalLength = 35f },
            AutoExposure = false,
            Exposure = 1f,
            Bloom = 0.057f,
            Vignette = 0.28f,
            Contrast = 0.105f,
            Temperature = -0.085f,
            Saturation = -0.055f,
            Grain = 0.002f,
        }));
    }

    // The inner edge of each gutter run as (x, from, to, height) down the alley, where the drips fall from.
    private static readonly Vector4[] Gutters =
    [
        new(-0.71f, 0f, 6f, 2.54f), new(-0.74f, 6f, 10f, 2.63f), new(-1.25f, 10f, 14.55f, 2.72f),
        new(-0.61f, 14.55f, 21.4f, 2.74f), new(-0.88f, 21.4f, 25.55f, 2.53f), new(-0.55f, 25.55f, 30f, 2.6f),
        new(0.76f, 0f, 7f, 2.64f), new(1f, 7f, 12f, 2.61f), new(0.86f, 12f, 16.45f, 2.58f),
        new(1.06f, 16.45f, 21.55f, 2.65f), new(1.23f, 21.55f, 27f, 2.63f),
    ];

    // How far down the alley the gutter drips start, past the camera.
    private const float NearestDrip = 3.55f;

    private void SpawnWeather()
    {
        var effects = new AlleyEffects(
            content.Texture("rain/dot.png"), content.Texture("rain/ripple.png"), content.Texture("rain/petals.png"),
            content.Texture("rain/steam.png"));
        world.Spawn(Transform.At(Street(new(-1.18f, 9.17f, 1.03f))), new Emitter(effects.Steam()));
        world.Spawn(Transform.At(Street(new(1.17f, 5.87f, 2.25f))), new Emitter(effects.Drips(.15f, 3.8f)));

        // The rain starts a little way past the camera, so no drop smears across the lens.
        world.Spawn(Transform.At(Street(new(0f, 19f, 9.5f))), new Emitter(effects.Rain(new Vector3(5.4f, 0f, 34f), 18_000f)));

        // Slabs span x = +/-1.05 m, from 3.53 to 30 m. Allow for the largest ring
        // at the edges and keep it just above the tilted stones and puddle plane.
        world.Spawn(Transform.At(Street(new(0f, 16.75f, 0.006f))), new Emitter(effects.Ripples(1.82f, 26f)));

        foreach (float x in new[] { -1.064f, 1.064f })
            world.Spawn(Transform.At(Street(new(x, 10.1f, .003f))), new Emitter(effects.Runoff()));

        // Each emitter's line runs along its x axis, so turn it to run down the alley.
        var alongAlley = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);
        foreach (var gutter in Gutters)
        {
            float from = MathF.Max(gutter.Y, NearestDrip);
            var middle = Street(new(gutter.X, (from + gutter.Z) / 2f, gutter.W - 0.04f));
            world.Spawn(new Transform(middle, alongAlley, Vector3.One), new Emitter(effects.Drips(gutter.Z - from, 1.8f)));
        }

        world.Spawn(Transform.At(Street(new(-0.2f, 7.1f, 2.8f))), new Emitter(effects.Petals(new Vector3(2.4f, 0.8f, 2.1f))));

        // A thin, drifting haze down the length of the alley, so the lamps and signs glow through the rain.
        var haze = new FogVolumeSettings(0.0035f)
        {
            Color = new Vector3(0.8f, 0.85f, 0.95f),
            EdgeFade = 0.3f,
            Noise = 0.5f,
            NoiseSize = 3f,
            Wind = AlleyEffects.Speed * new Vector3(0.12f, 0.02f, -0.25f),
        };
        world.Spawn(new Transform(Street(new(0f, 17f, 1.6f)), Quaternion.Identity, new Vector3(4.8f, 3.2f, 36f)),
            new FogVolume(FogShape.Box, haze));
    }

    // Blender street coordinates (x, distance down the alley, height) to the world.
    private static Vector3 Street(Vector3 street) => new(street.X, street.Z, -street.Y);

    // Use the higher-resolution shadow profile for extra local casters and denser cloth.
    private bool FullDetail => graphics.Shadowing.ShadowResolution >= 2048;

    private void SpawnLights()
    {
        // Low reflected light on the wet pavement.
        Light(new(0.74f, 8.85f, 0.62f), new(2.1f, 0.018f, 0.81f), 2.95f);
        Light(new(-0.49f, 10.1f, 0.86f), new(1.55f, 0.24f, 0.04f), 4.5f);
        Light(new(0.65f, 7.65f, 0.47f), new(0.78f, 0.007f, 0.24f), 3.1f);
        Light(new(-0.25f, 8.25f, 0.51f), new(1.95f, 0.55f, 0.11f), 2.85f);

        // Shop windows and cool fill along the bicycle.
        Light(new(-0.62f, 5.84f, 1.28f), new(0.63f, 0.32f, 0.115f), 1.28f);
        Light(new(-0.22f, 6.5f, 0.84f), new(0.36f, 0.66f, 1.42f), 2.5f);
        Light(new(-0.74f, 4.65f, 1.03f), new(1.28f, 0.48f, 0.16f), 2.65f, shadows: FullDetail);
        Light(new(0.1f, 5.3f, 1.6f), new(0.28f, 0.39f, 0.84f), 3.8f);
        Light(new(-0.36f, 7.65f, 1.4f), new(0.75f, 0.39f, 0.15f), 2.25f);

        // Raking lantern light picks out the basket rim and brake cables.
        Light(new(-1.04f, 6.85f, 1.42f), new(0.94f, 0.47f, 0.14f), 1.32f);

        // Window bounce on the camellia and the planter under the lantern.
        Light(new(-0.96f, 2.25f, 1.54f), new(0.82f, 0.74f, 0.52f), 1.75f);
        world.Spawn(new AreaLight(Street(new(-1.61f, 2.25f, 1.54f)),
            -Vector3.UnitZ * 0.64f, Vector3.UnitY * 0.48f, new(2.1f, 1.88f, 1.32f), 1.75f)
        {
            Emission = new Rendition.LightCookie(2, 2, [255, 255, 110, 165]),
        });
        Light(new(-1.21f, 2.69f, 2.36f), new(0.84f, 1.07f, 1.35f), 1.22f);
        Light(new(-0.71f, 6.72f, 1.54f), new(0.42f, 0.28f, 0.095f), 1.72f);

        SpawnLanternsAndSigns();
        SpawnStreetLights();
    }

    private void SpawnLanternsAndSigns()
    {
        // Keep the light sources steady as the paper shades sway. Even a small
        // shift moves bright highlights and shadow edges across the eaves.
        HangLantern(0, new(-1.46f, 3.528f, 2.77f), .85f);
        Light(new(-1.11f, 3.498f, 1.94f), new(1.45f, 0.42f, 0.055f), 2.7f);
        HangLantern(1, new(-1.01f, 6.25f, 2.65f), .53f);
        Light(new(-0.82f, 6.17f, 2f), new(3.85f, 1.68f, 0.46f), 2.85f, shadows: true);
        HangLantern(2, new(-.89f, 9.3f, 2.65f), .57f);
        Light(new(-0.72f, 9.24f, 1.96f), new(2.1f, 0.155f, 0.025f), 2.52f);
        HangLantern(3, new(-.715f, 12.2f, 2.79f), .755f);
        Light(new(-0.51f, 12.16f, 1.93f), new(1.72f, 0.13f, 0.028f), 2.4f);
        Light(new(1.31f, 5.84f, 1.79f), new(0.81f, 0.006f, 0.25f), 1.48f, shadows: FullDetail);
        world.Spawn(new AreaLight(Street(new(1.32f, 6.84f, 1.85f)),
            Vector3.UnitY * 0.34f, Vector3.UnitX * 0.045f, new(0.52f, 0.005f, 0.16f), 1.55f) { Tube = true });
        // Cool street bounce across the crate rims and the condenser door.
        Light(new(0.86f, 4.12f, 1.22f), new(0.23f, 0.29f, 0.39f), 1.82f);
        Light(new(1.02f, 4.42f, 1.01f), new(0.26f, 0.19f, 0.12f), 0.84f);
        Light(new(-0.92f, 17.8f, 0.55f), new(0.013f, 0.73f, 1.55f), 3f);
        Light(new(1.2f, 28.9f, 1.6f), new(2.4f, 0.95f, 0.24f), 3.5f);
        Light(new(-0.9f, 32f, 2.1f), new(0.27f, 0.57f, 1.38f), 4f);
    }

    private void SpawnStreetLights()
    {
        // Skylight through the canopy and hanging lamps.
        Light(new(0.32f, 7.1f, 3.85f), new(1.24f, 3.38f, 8.65f), 5f);
        Light(new(0.25f, 14f, 4f), new(0.44f, 0.98f, 2.45f), 4.7f);
        Light(new(-0.2f, 22f, 4f), new(0.42f, 0.69f, 1.6f), 7f);
        Light(new(1.12f, 8.52f, 2.05f), new(2.2f, 0.83f, 0.21f), 3.4f, shadows: FullDetail);
        Light(new(-1.03f, 13f, 2.3f), new(1.8f, 0.64f, 0.14f), 4f);
        Light(new(1.04f, 15.46f, 2.14f), new(2f, 0.76f, 0.17f), 4f);
        world.Spawn(new AreaLight(Street(new(1.1f, 21.13f, 2.33f)),
            Vector3.UnitX * 0.21f, Vector3.UnitZ * 0.21f, new(2f, 0.71f, 0.18f), 4f) { Disk = true });
        Light(new(-0.98f, 24f, 2.46f), new(2f, 0.72f, 0.16f), 4f);
    }

    // Positions use Blender street coordinates, with distance measured down the alley.
    // A street position is (x, distance, height).
    private void Light(Vector3 street, Vector3 color, float range, bool shadows = false) =>
        world.Spawn(new PointLight(Street(street), color, range)
        {
            Radius = 0.18f,
            Shadows = shadows,
        });

    private readonly record struct Pendant(float Length, float Phase);
    private Entity _wind;

    private void HangLantern(int index, Vector3 mount, float length)
    {
        var lamp = world.Spawn(Transform.At(Street(mount)), new Model(content.Model($"lantern-{index}.glb")),
            new Pendant(length, mount.Y * 0.83f));
        // Only the nearest lantern can touch the noren.
        if (index == 0)
        {
            world.Add(lamp, Collider.Capsule(0.52f, 0.17f, -Vector3.UnitY * (length + 0.26f)));
            world.Add(lamp, Body.Kinematic);
        }
    }

    private void HangCurtains()
    {
        _wind = world.Spawn(Breeze(0f));
        // Heavier, damp cotton catches less wind and settles sooner between gusts.
        var cotton = Fabric.Cotton with
        {
            MassPerSquareMetre = 0.5f, Drag = 0.59f, Lift = 0.08f, LinearDamping = 0.38f,
        };
        var plain = content.Surface("materials/striped.material.json");
        var printed = content.Surface("materials/plum.material.cs");
        float[] lengths = [0.869f, 0.858f, 0.897f, 0.853f, 0.88f];
        var facing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);
        for (int i = 0; i < lengths.Length; i++)
        {
            var top = Street(new(-1.584f, 2.47f + i * 0.686f, 2.357f));
            world.Spawn(new Transform(top, facing, Vector3.One),
                Cloth.Sheet(0.67f, lengths[i], cotton, ClothEdge.TopCorners | ClothEdge.TopMiddle, FullDetail ? 23f : 17f).Gathered(0.055f),
                new ClothLook(i == 3 ? printed : plain) { Thickness = 0.002f });
        }
    }

    private static Wind Breeze(float t) => new(new Vector3(0.46f, 0f, 1f),
        0.06f + 0.018f * MathF.Sin(t * 1.37f) + 0.009f * MathF.Sin(t * 2.7f), 0.38f);

    private static Camera View(float push)
    {
        var direction = new Vector3(-0.2f, 0f, -1f);
        var eye = new Vector3(.32f, 1.48f, -.65f) + direction * (.28f * push * push * (3f - 2f * push));
        return new Camera(eye, eye + direction, .5632f);
    }

    public void Update(GameTime time)
    {
        // Physics uses scaled time. Keep camera controls on wall time.
        time.Scale = AlleyEffects.Pace;
        float t = (float)time.TotalSeconds * AlleyEffects.Pace;
        if (input.Pressed(Key.P)) _moving = !_moving;
        _push = Math.Clamp(_push + (_moving ? 1f : -1f) * time.TickSeconds / 12f, 0f, 1f);
        world.Get<Camera>(_camera) = View(_push);
        foreach (var rotor in world.Query<Rotor, Transform>())
            rotor.Second.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, t * rotor.First.Speed);

        var breeze = Breeze(t);
        world.Get<Wind>(_wind) = breeze;
        var axis = Vector3.Normalize(Vector3.Cross(-Vector3.UnitY, breeze.Direction));
        foreach (var row in world.Query<Pendant, Transform>())
        {
            var lamp = row.First;
            float frequency = MathF.Sqrt(9.81f / lamp.Length);
            float angle = breeze.Strength * (0.18f + 0.25f * MathF.Sin(frequency * t + lamp.Phase));
            var rotation = Quaternion.CreateFromAxisAngle(axis, angle);
            row.Second.Rotation = rotation;
        }
    }
}
