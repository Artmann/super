using System.Numerics;
using Examples;
using Rendition;
using Super;

namespace Forge;

/// <summary>
/// A smithy's yard on a rainy night, to show particles simulated on the GPU. A trip hammer beats the anvil, throwing
/// sparks that bounce and skitter over the floor and chips of scale that tumble as models. The forge's flames are a
/// flipbook, with embers curling up out of them and smoke rolling out of the chimney. Rain falls on the whole yard and
/// splashes where it hits the roof, the anvil and the ground, and a quintain's sword swings round, leaving a trail.
/// </summary>
public sealed class ForgeGame(World world, Content content) : IGame
{
    /// <summary>Seconds between the hammer's blows. The sparks burst on each, as the hammer lands.</summary>
    public const float StrikeSeconds = 1.5f;

    // How far the hammer rises, in radians, and how far its head hangs from the pivot along the beam and below it.
    private const float Lift = 0.45f;
    private static readonly Vector3 HeadOffset = new(-1.5f, -0.2f, 0f);
    private static readonly Vector3 HeadSize = new(0.32f, 0.34f, 0.3f);

    private static readonly Vector3 AnvilTop = new(0.8f, 0.875f, 0.2f);
    private static readonly Vector3 Pivot = AnvilTop - HeadOffset + new Vector3(0f, HeadSize.Y * 0.5f, 0f);
    private static readonly Vector3 Hearth = new(-1.7f, 0f, -0.9f);
    private static readonly Vector3 Quintain = new(5.2f, 0f, 2.6f);

    private Entity _beam;
    private Entity _arm;

    /// <summary>The hammer's head, which comes down on the anvil at every multiple of <see cref="StrikeSeconds"/>.</summary>
    public Entity Head { get; private set; }

    public void Load()
    {
        var dot = content.Texture("textures/dot.png");
        Night();
        Yard();
        Anvil(dot);
        Forge(content.Texture("textures/flames.png"));
        Sword();
        world.Spawn(Transform.At(new Vector3(0f, 9f, -1f)), new Emitter(ForgeEffects.Rain(dot)));
    }

    public void Update(GameTime time)
    {
        float seconds = time.Tick / (float)time.TicksPerSecond;
        var hammer = Matrix4x4.CreateFromAxisAngle(Vector3.UnitZ, -Raised(seconds)) * Matrix4x4.CreateTranslation(Pivot);
        world.Get<Transform>(_beam) = Transform.From(Matrix4x4.CreateScale(1.7f, 0.14f, 0.14f) * Matrix4x4.CreateTranslation(-0.75f, 0f, 0f) * hammer);
        world.Get<Transform>(Head) = Transform.From(Matrix4x4.CreateScale(HeadSize) * Matrix4x4.CreateTranslation(HeadOffset) * hammer);

        // The quintain turns 0.6 times a second, its arm rocking up and down so the trail doesn't lie in one circle.
        var tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.3f * MathF.Sin(seconds * 1.7f));
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, seconds * MathF.Tau * 0.6f);
        world.Get<Transform>(_arm) = new Transform(Quintain + new Vector3(0f, 1.7f, 0f), turn * tilt, Vector3.One);
        Flicker.Update(world, seconds);
    }

    // How far the hammer is raised at a time: lifted slowly through most of a blow, then dropped onto the anvil, where it
    // lands at every multiple of StrikeSeconds, as the Emitter bursts its sparks.
    private static float Raised(float seconds)
    {
        float phase = seconds / StrikeSeconds % 1f;
        if (phase < 0.8f)
        {
            float rise = phase / 0.8f;
            return Lift * rise * rise * (3f - 2f * rise);
        }

        float fall = (phase - 0.8f) / 0.2f;
        return Lift * (1f - fall * fall);
    }

    private void Night()
    {
        world.Spawn(new Camera(new Vector3(1.6f, 5.2f, 13.5f), new Vector3(1.2f, 1.7f, 0f), 0.6f));
        world.Spawn(
            new Sun(new Vector3(-0.4f, 0.8f, 0.45f), new Vector3(0.3f, 0.36f, 0.5f)),
            new Sky(new SkySettings
            {
                Zenith = new Vector3(0.02f, 0.03f, 0.06f),
                Horizon = new Vector3(0.05f, 0.06f, 0.09f),
                Ground = new Vector3(0.02f, 0.02f, 0.02f),
                Brightness = 0.5f,
                Fog = new FogSettings(Density: 0.02f, Height: 0f, Falloff: 0.2f, SunScatter: 0f),
            }),
            new Shadows(12f, 2),
            new Finish(new PostSettings { Exposure = 0.9f, Bloom = 0.08f, Vignette = 0.35f }));
    }

    // The wet stone yard, and the shelter over the anvil and the forge: four posts and a roof the rain runs off.
    private void Yard()
    {
        world.Spawn(new Transform(new Vector3(0f, -0.05f, 0f), Quaternion.Identity, new Vector3(60f, 0.1f, 60f)), new Model(ModelRef.Cube, new Vector3(0.1f, 0.1f, 0.11f)));
        foreach (var (x, z) in new[] { (-3.3f, -2.3f), (3.3f, -2.3f), (-3.3f, 2.3f), (3.3f, 2.3f) })
        {
            Box(new Vector3(x, 1.6f, z), new Vector3(0.2f, 3.2f, 0.2f), Colors.Wood);
        }

        Box(new Vector3(0f, 3.3f, 0f), new Vector3(7.2f, 0.2f, 5.2f), new Vector3(0.22f, 0.15f, 0.1f));
    }

    // The anvil and the trip hammer that beats it, a beam on a post with an iron head, and the sparks it strikes.
    private void Anvil(TextureRef dot)
    {
        Box(new Vector3(AnvilTop.X, 0.275f, AnvilTop.Z), new Vector3(0.45f, 0.55f, 0.4f), Colors.Iron);
        Box(new Vector3(AnvilTop.X, 0.575f, AnvilTop.Z), new Vector3(0.25f, 0.05f, 0.22f), Colors.Iron);
        Box(new Vector3(AnvilTop.X, AnvilTop.Y - 0.1375f, AnvilTop.Z), new Vector3(0.95f, 0.275f, 0.32f), Colors.Iron);
        Box(new Vector3(Pivot.X, Pivot.Y * 0.5f, Pivot.Z - 0.18f), new Vector3(0.2f, Pivot.Y + 0.1f, 0.12f), Colors.Wood);
        _beam = world.Spawn(Transform.At(Pivot), new Model(ModelRef.Cube, Colors.Wood));
        Head = world.Spawn(Transform.At(Pivot), new Model(ModelRef.Cube, Colors.Iron));
        world.Spawn(Transform.At(AnvilTop + new Vector3(0f, 0.01f, 0f)), new Emitter(ForgeEffects.Strike(dot), StrikeSeconds));

        // A lantern hung from the roof, so the anvil and the hammer show against the dark.
        var lamp = new Vector3(3f, 2.3f, 1.2f);
        world.Spawn(new PointLight(new Vector3(1.4f, 2.9f, 1.2f), lamp, 5f), new Flicker(lamp, 0.04f, 7f, 1f));
    }

    // The stone hearth, its fire and glow, and the chimney through the roof with smoke coming out of it.
    private void Forge(TextureRef flames)
    {
        Box(Hearth + new Vector3(0f, 0.4f, 0f), new Vector3(1.5f, 0.8f, 1.1f), Colors.Stone);
        Box(Hearth + new Vector3(0f, 0.82f, 0.05f), new Vector3(1.1f, 0.05f, 0.7f), new Vector3(0.25f, 0.05f, 0.02f));
        Box(Hearth + new Vector3(0f, 2.6f, -0.45f), new Vector3(0.7f, 3.6f, 0.5f), Colors.Stone);
        world.Spawn(Transform.At(Hearth + new Vector3(0f, 0.84f, 0.05f)), new Emitter(ForgeEffects.Fire(flames)));
        world.Spawn(Transform.At(Hearth + new Vector3(0f, 4.45f, -0.45f)), new Emitter(ForgeEffects.Smoke));
        var glow = new Vector3(7f, 2.8f, 0.8f);
        world.Spawn(new PointLight(Hearth + new Vector3(0f, 1.3f, 0.9f), glow, 7f), new Flicker(glow, 0.12f, 11f, 0f, 0.06f, 23f));
    }

    // A quintain out in the rain: a post with an arm that swings round, a sword at its end, and the trail at the sword's tip.
    private void Sword()
    {
        Box(Quintain + new Vector3(0f, 0.85f, 0f), new Vector3(0.2f, 1.7f, 0.2f), Colors.Wood);
        _arm = world.Spawn(Transform.At(Quintain + new Vector3(0f, 1.7f, 0f)));
        Part(new Vector3(0.35f, 0f, 0f), new Vector3(0.8f, 0.08f, 0.08f), Colors.Wood);
        Part(new Vector3(0.78f, 0f, 0f), new Vector3(0.06f, 0.05f, 0.3f), Colors.Iron);
        Part(new Vector3(1.3f, 0f, 0f), new Vector3(1f, 0.03f, 0.08f), new Vector3(0.7f, 0.72f, 0.75f));
        world.Spawn(Transform.At(new Vector3(1.78f, 0f, 0f)), new Parent(_arm), new Emitter(ForgeEffects.Trail));
    }

    private void Part(Vector3 at, Vector3 size, Vector3 color) =>
        world.Spawn(new Transform(at, Quaternion.Identity, size), new Parent(_arm), new Model(ModelRef.Cube, color));

    private void Box(Vector3 at, Vector3 size, Vector3 color) =>
        world.Spawn(new Transform(at, Quaternion.Identity, size), new Model(ModelRef.Cube, color), new Static());

    private static class Colors
    {
        public static readonly Vector3 Wood = new(0.3f, 0.2f, 0.12f);
        public static readonly Vector3 Iron = new(0.2f, 0.2f, 0.22f);
        public static readonly Vector3 Stone = new(0.32f, 0.3f, 0.28f);
    }
}
