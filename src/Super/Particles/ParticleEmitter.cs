using System.Globalization;
using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// One kind of particle, built from nodes the way a particle system is in Unity or
/// Unreal: where they're born, how they start moving, the forces on them and how they
/// look over their lives. Each call adds a node and gives back a new emitter, so a shared
/// one is never changed and a variation is one more call:
/// <code>
/// static readonly ParticleEmitter Dust = new ParticleEmitter(count: 40, lifetime: 1.6f)
///     .FromLine()
///     .Outward(2.2f)
///     .Drag(2.5f)
///     .Gravity(new Vector3(0f, 0.25f, 0f))
///     .Size(0.5f, 1.8f)
///     .Color(tan, grey)
///     .Fade(0.1f, 0.6f);
/// </code>
/// Nothing is simulated from frame to frame: each particle is worked out from the key,
/// its number and the age, so a paused, loaded or recorded game shows the same puff.
/// Draw one with <see cref="ViewEffects.Particles(int, ParticleEffect, Vector3, float)"/>, or put
/// several on a timeline in a <see cref="ParticleEffect"/>.
/// </summary>
/// <remarks>
/// The timing, the shape, the count, the lifetime and the seed have one setting each, and
/// setting one again replaces it. Every other node stacks: speeds and forces add up,
/// motions apply in turn, and sizes, colors and opacities multiply, starting from one
/// metre wide, white and solid. Spawn shapes and speeds are in the emitter's own space
/// and follow the transform it's drawn with; gravity, wind, sizes and colors are in the
/// world. The nodes are extension methods by stage: <see cref="ParticleSpawning"/> for when
/// and where particles are born, <see cref="ParticleMotion"/> for speeds, forces and motions,
/// and <see cref="ParticleLooks"/> for how they look.
/// </remarks>
public sealed class ParticleEmitter
{
    internal const uint ShapeSalt = 64;
    private const uint CountSalt = 96;

    private readonly ParticleNode[] _nodes;
    private readonly ParticleStages _stages;
    private ParticleEffect? _alone;

    /// <summary>An emitter that bursts this many particles from a point, each lasting about this many seconds.</summary>
    /// <param name="lifetimeSpread">How much lifetimes differ, as a fraction: 0.3 gives 70% to 130%. 0 to 0.9.</param>
    public ParticleEmitter(int count, float lifetime, float lifetimeSpread = 0.3f)
        : this(
            new ParticleSettings
            {
                Count = ParticleChecks.Count(count),
                Lifetime = ParticleChecks.Lifetime(lifetime),
                LifetimeSpread = ParticleChecks.Fraction(lifetimeSpread, nameof(lifetimeSpread), 0.9f),
                Birth = BurstNode.Instance,
                Shape = PointNode.Instance,
            },
            [])
    {
    }

    private ParticleEmitter(ParticleSettings settings, ParticleNode[] nodes)
    {
        Settings = settings;
        _nodes = nodes;
        _stages = new ParticleStages(nodes);
    }

    /// <summary>The most particles an emitter can have, the whole budget of simulated particles.</summary>
    public const int MaxSimulated = Particle.MaxSimulated;

    /// <summary>
    /// How many particles there are at most, from 1 to <see cref="MaxSimulated"/>. A simulated emitter keeps this many
    /// alive at once. One worked out from its age draws at most <see cref="Particle.MaxPerFrame"/> a frame in all.
    /// </summary>
    public int Count => Settings.Count;

    /// <summary>Whether it steps on the GPU every tick, from <see cref="ParticleSimulation.Simulated"/>.</summary>
    public bool IsSimulated => Settings.Simulated;

    /// <summary>How long each particle lasts on average, in seconds.</summary>
    public float Lifetime => Settings.Lifetime;

    public float LifetimeSpread => Settings.LifetimeSpread;

    /// <summary>
    /// Seconds from the start until the last particle has gone, with the ones its hits and deaths start. Past this,
    /// drawing adds nothing.
    /// </summary>
    public float Duration => Settings.Birth.LastBirth() + Lifetime * (1f + LifetimeSpread) + EventNode.Lingering(_nodes);

    /// <summary>The settings with one value each: the count, the lifetime, the seed, the timing and the shape.</summary>
    internal ParticleSettings Settings { get; }

    /// <summary>The nodes after the timing and the shape, in the order they were added.</summary>
    internal ReadOnlySpan<ParticleNode> Nodes => _nodes;

    /// <summary>An effect of this emitter alone, made once, so drawing an emitter allocates nothing.</summary>
    public static implicit operator ParticleEffect(ParticleEmitter emitter) =>
        emitter._alone ??= new ParticleEffect().Add(emitter);

    /// <summary>Changes how many particles there are.</summary>
    public ParticleEmitter WithCount(int count) => With(Settings with { Count = ParticleChecks.Count(count), Fewest = 0 });

    /// <summary>Gives every key a number of particles of its own, from the first to the second, so two bursts aren't the same size.</summary>
    public ParticleEmitter WithCount(int from, int to)
    {
        ParticleChecks.Count(to);
        if (from < 1 || from > to)
        {
            throw new ArgumentOutOfRangeException(nameof(from), from, $"The fewest particles must be from 1 to the most, {to}.");
        }

        return With(Settings with { Count = to, Fewest = from });
    }

    /// <summary>Changes how long particles last, and how much that differs, as a fraction from 0 to 0.9.</summary>
    public ParticleEmitter WithLifetime(float lifetime, float spread = 0.3f) =>
        With(Settings with { Lifetime = ParticleChecks.Lifetime(lifetime), LifetimeSpread = ParticleChecks.Fraction(spread, nameof(spread), 0.9f) });

    /// <summary>Changes the pattern for every key, so two emitters that are otherwise alike don't match.</summary>
    public ParticleEmitter Seed(int seed) => With(Settings with { Seed = seed });

    /// <summary>Lists the emitter's nodes in order, which helps when a puff doesn't look as expected.</summary>
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"ParticleEmitter {Count} x {Lifetime} s{(IsSimulated ? ", Simulated" : "")}: {string.Join(" -> ", new ParticleNode[] { Settings.Birth, Settings.Shape }.Concat(_nodes))}");

    /// <summary>
    /// Adds the particles alive at this age. The seed comes from the key and the place in
    /// the effect; the placement says where the emitter is drawn.
    /// </summary>
    internal void Emit(uint seed, float age, in ParticlePlacement placement, List<Particle> into)
    {
        if (!(age >= 0f) || age >= Duration)
        {
            return;
        }

        var settings = Settings;
        uint emitterSeed = ParticleHash.Mix(seed ^ ParticleHash.Seed(settings.Seed));
        int count = settings.Fewest > 0
            ? Math.Min(settings.Fewest + (int)(new ParticleDice(emitterSeed, CountSalt).Roll(0) * (settings.Count - settings.Fewest + 1)), settings.Count)
            : settings.Count;
        for (int i = 0; i < count; i++)
        {
            uint particle = ParticleHash.Mix(emitterSeed + unchecked((uint)i * 0x85EBCA6Bu));
            var core = new ParticleDice(particle, 0);
            float birth = settings.Birth.Birth(i, count, core.Roll(0));
            float life = settings.Lifetime * (1f + settings.LifetimeSpread * core.Signed(1));
            float t = age - birth;
            if (t < 0f || t >= life)
            {
                continue;
            }

            into.Add(At((particle, core, t, life), placement));
        }
    }

    private Particle At((uint Particle, ParticleDice Core, float Age, float Life) sample, in ParticlePlacement placement)
    {
        var (particle, core, t, life) = sample;
        var (start, outward) = Settings.Shape.Start(new ParticleDice(particle, ShapeSalt));
        var source = placement.Stretched(start);
        var position = _stages.PositionAt(particle, t, source, outward, placement);
        float turn = Settings.Sprite?.StartAngle ?? core.Roll(2) * MathF.Tau;
        var look = _stages.AppearanceAt(particle, t, t / life, turn);
        var draw = new Particle
        {
            Position = position,
            Size = look.Size,
            Color = new Vector4(look.Color, look.Opacity),
            Rotation = look.Rotation,
            Variant = core.Roll(3) * 64f,
            Glow = look.Glow,
        };
        if (Settings.Sprite is { } sprite)
        {
            ParticleSprites.Put(ref draw, sprite, t, life, core.Roll(4));
            if (sprite.Flat)
            {
                draw.Facing = placement.Facing;
            }

            if (sprite.StretchSeconds > 0f)
            {
                const float step = 0.01f;
                var next = _stages.PositionAt(particle, t + step, source, outward, placement);
                draw.Stretch = (next - position) * (sprite.StretchSeconds / step);
            }
        }

        return draw;
    }

    /// <summary>The same nodes with other settings, such as another shape.</summary>
    internal ParticleEmitter With(ParticleSettings settings) => new(settings, _nodes);

    /// <summary>The same settings with one more node at the end.</summary>
    internal ParticleEmitter Then(ParticleNode node) => new(Settings, [.. _nodes, node]);
}

/// <summary>What an emitter has one of each: how many particles, how long they last, its seed, when they're born and where.</summary>
internal readonly record struct ParticleSettings
{
    public required int Count { get; init; }

    /// <summary>The fewest particles a key can get, when the count is a range. Zero when every key gets <see cref="Count"/>.</summary>
    public int Fewest { get; init; }

    public required float Lifetime { get; init; }

    public required float LifetimeSpread { get; init; }

    public int Seed { get; init; }

    /// <summary>Whether the particles are kept on the GPU and stepped every tick, rather than worked out from their age.</summary>
    public bool Simulated { get; init; }

    /// <summary>Whether each particle is drawn as a strip back to the one born before it, from <see cref="ParticleSimulation.Ribbon"/>.</summary>
    public bool Ribbon { get; init; }

    /// <summary>The model each particle is drawn as, and its tint, from <see cref="ParticleSimulation.Model"/>; null for sprites.</summary>
    public (ModelRef Model, Vector3? Color)? Model { get; init; }

    public required BirthNode Birth { get; init; }

    public required ShapeNode Shape { get; init; }

    public ParticleSprite? Sprite { get; init; }
}
