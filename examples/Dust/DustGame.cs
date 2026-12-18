using System.Numerics;
using Super;

namespace Dust;

/// <summary>
/// Trees falling in a clearing, over and over. Dust puffs off the stump as each one goes
/// and billows up along the trunk where it lands. Every puff is worked out from how long
/// ago its tree fell, so pausing or recording shows the same dust.
/// </summary>
public sealed class DustGame(World world) : IGame
{
    private const float FallSeconds = 1.1f;
    private const float CycleSeconds = 4f;
    private const float TrunkLength = 6f;
    private const float TrunkWidth = 0.35f;
    private const int DustKey = 1000;

    /// <summary>Earthy dust kicked up off dry ground along the whole trunk where it lands.</summary>
    public static readonly ParticleEmitter GroundDust = new ParticleEmitter(count: 40, lifetime: 1.6f)
        .Over(0.15f)
        .FromLine()
        .Outward(2.2f)
        .Scatter(0.4f)
        .Velocity(new Vector3(0f, 0.6f, 0f))
        .Billows(opacity: 0.6f)
        .Size(0.5f, 1.8f);

    /// <summary>A smaller puff round the foot of the tree as it gives way.</summary>
    public static readonly ParticleEmitter StumpPuff = new ParticleEmitter(count: 14, lifetime: 1.2f)
        .FromDisc(0.3f)
        .Outward(1.2f)
        .Velocity(new Vector3(0f, 0.6f, 0f))
        .Billows(opacity: 0.35f)
        .Size(0.3f, 1f);

    /// <summary>
    /// The whole fall, drawn along the line from the stump to where the crown lands: the
    /// puff at the start of the line straight away, the dust when the trunk hits.
    /// </summary>
    public static readonly ParticleEffect TreeFall = new ParticleEffect()
        .Add(StumpPuff, offset: new Vector3(-0.5f, 0f, 0f))
        .Add(GroundDust, delay: FallSeconds);

    /// <summary>
    /// A fountain of 100,000 drops, simulated on the GPU: each drop keeps where it is from frame to frame, so a
    /// fountain can run for as long as its entity is there.
    /// </summary>
    public static readonly ParticleEmitter Fountain = new ParticleEmitter(count: 100_000, lifetime: 1.5f, lifetimeSpread: 0.1f)
        .Simulated()
        .Rate(65_000f)
        .FromDisc(0.08f)
        .Cone(Vector3.UnitY, angle: 0.15f, speed: 7f)
        .Gravity(9.8f)
        .Drag(0.3f)
        .Color(new Vector3(0.7f, 0.85f, 1f), new Vector3(0.45f, 0.6f, 0.8f))
        .Opacity(0.25f)
        .Fade(0.05f, 0.25f)
        .Size(0.025f, 0.05f);

    private static readonly Vector3 FountainAt = new(1.5f, 0f, -1.5f);

    private static readonly Tree[] Trees =
    [
        new(new Vector3(-2f, 0f, 1f), 0.3f, 0f),
        new(new Vector3(3f, 0f, -3f), 2.4f, 1.6f),
        new(new Vector3(-5f, 0f, -6f), 4.2f, 2.7f),
    ];

    private readonly Entity[] _trunks = new Entity[Trees.Length];
    private long _tick;
    private int _ticksPerSecond = 60;

    public void Load()
    {
        world.Spawn(new Camera(new Vector3(4f, 3.2f, 9f), new Vector3(-0.5f, 0.8f, -1.5f), MathF.PI / 4f));
        world.Spawn(
            new Sun(new Vector3(0.6f, 0.8f, 0.35f), new Vector3(3.4f, 2.9f, 2.3f)),
            new Sky(new SkySettings
        {
            Zenith = new Vector3(0.25f, 0.45f, 0.85f),
            Horizon = new Vector3(0.85f, 0.75f, 0.6f),
            Ground = new Vector3(0.3f, 0.25f, 0.18f),
            Brightness = 0.6f,
            HazeStart = 20f,
            HazeEnd = 90f,
            }),
            new Shadows(10f, 2));
        world.Spawn(new Transform(new Vector3(0f, -0.05f, 0f), Quaternion.Identity, new Vector3(60f, 0.1f, 60f)), new Model(ModelRef.Cube, new Vector3(0.2f, 0.26f, 0.1f)));
        for (int i = 0; i < Trees.Length; i++)
        {
            var foot = Trees[i].Foot;
            world.Spawn(new Transform(foot + new Vector3(0f, 0.15f, 0f), Quaternion.Identity, new Vector3(0.45f, 0.3f, 0.45f)), new Model(ModelRef.Cube, new Vector3(0.4f, 0.3f, 0.2f)));
            _trunks[i] = world.Spawn(Trunk(Trees[i], 0f), new Model(ModelRef.Cube, new Vector3(0.36f, 0.24f, 0.15f)));
        }

        world.Spawn(new Transform(FountainAt + new Vector3(0f, 0.1f, 0f), Quaternion.Identity, new Vector3(1.2f, 0.2f, 1.2f)), new Model(ModelRef.Cube, new Vector3(0.45f, 0.43f, 0.4f)));
        world.Spawn(Transform.At(FountainAt + new Vector3(0f, 0.2f, 0f)), new Emitter(Fountain));
    }

    public void Update(GameTime time)
    {
        _tick = time.Tick;
        _ticksPerSecond = time.TicksPerSecond;
        for (int i = 0; i < Trees.Length; i++)
        {
            var (_, fellAt) = Fall(Trees[i], _tick);
            world.Get<Transform>(_trunks[i]) = Trunk(Trees[i], (float)(_tick - fellAt) / _ticksPerSecond);
        }
    }

    // Only the dust is drawn here: it lies along the fallen trunk, which no emitter does.
    public void Draw(View view)
    {
        for (int i = 0; i < Trees.Length; i++)
        {
            var tree = Trees[i];
            var (cycle, fellAt) = Fall(tree, _tick);
            var direction = new Vector3(MathF.Cos(tree.Heading), 0f, MathF.Sin(tree.Heading));

            // Each cycle has its own number, which names its dust so no two falls look alike. From the stump to the
            // crown, so the puff sits at the foot and the dust along the trunk.
            int key = DustKey + i * 10_000 + (int)cycle;
            view.Effects.Particles(key, TreeFall, tree.Foot, tree.Foot + direction * TrunkLength, view.SecondsSince(fellAt));
        }
    }

    // Which fall the tree is on at a tick, and the tick it began.
    private (long Cycle, long FellAt) Fall(in Tree tree, long tick)
    {
        long offsetTicks = (long)(tree.Offset * _ticksPerSecond);
        long cycleTicks = (long)(CycleSeconds * _ticksPerSecond);
        long cycle = Math.Max(tick - offsetTicks, 0) / cycleTicks;
        return (cycle, offsetTicks + cycle * cycleTicks);
    }

    // A trunk standing on the ground, tipped over about its foot, a number of seconds into its fall.
    private static Transform Trunk(in Tree tree, float since)
    {
        var direction = new Vector3(MathF.Cos(tree.Heading), 0f, MathF.Sin(tree.Heading));
        float fallen = Math.Clamp(since / FallSeconds, 0f, 1f);
        float tilt = fallen * fallen * MathF.PI * 0.5f;
        var axis = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, direction));
        return Transform.From(Matrix4x4.CreateScale(TrunkWidth, TrunkLength, TrunkWidth)
            * Matrix4x4.CreateTranslation(0f, TrunkLength * 0.5f + TrunkWidth * 0.5f * fallen, 0f)
            * Matrix4x4.CreateFromAxisAngle(axis, tilt)
            * Matrix4x4.CreateTranslation(tree.Foot));
    }

    private readonly record struct Tree(Vector3 Foot, float Heading, float Offset);
}

/// <summary>The looks shared by every kind of dust here, kept in one place like any other code.</summary>
public static class DustLooks
{
    /// <summary>Slowed by the air, drifting up as warm dust does, tan fading greyer as it thins.</summary>
    public static ParticleEmitter Billows(this ParticleEmitter emitter, float opacity) => emitter
        .Drag(2.5f)
        .Gravity(new Vector3(0f, 0.25f, 0f))
        .Color(new Vector3(0.55f, 0.42f, 0.28f), new Vector3(0.5f, 0.45f, 0.38f))
        .Opacity(opacity)
        .Fade(0.1f, 0.6f)
        .Spin(0.5f);
}
