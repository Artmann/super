using System.Numerics;
using System.Runtime.InteropServices;

namespace Rendition;

/// <summary>
/// What one op of a simulated emitter does. The codes are grouped by stage: spawn ops run once when a particle is born,
/// update ops every tick, and write ops when the particles are drawn, worked out from each one's age.
/// </summary>
public enum ParticleOpCode : uint
{
    // Spawn: where a particle starts and how fast.
    ShapePoint,
    ShapeLine,
    ShapeBox,
    ShapeDisc,
    ShapeSphere,
    ShapeTriangles,
    SpeedVelocity,
    SpeedOutward,
    SpeedScatter,
    SpeedCone,

    // Update: the forces, added up each tick.
    ForceGravity,
    ForceDrag,
    ForceWind,
    ForceCurl,
    ForceAttract,
    ForceVortex,

    // Update, after the flight: what the particle runs into.
    CollideFloor,
    CollideDepth,

    // Write: motions on top of where the flight put it, then the looks.
    MotionWobble,
    MotionSwirl,
    LookSize,
    LookGradient,
    LookGradientBetween,
    LookOpacityStops,
    LookOpacity,
    LookGlow,
    LookFade,
    LookFlicker,
    LookSpin,
}

/// <summary>
/// One step of a simulated emitter, as the GPU reads it: 48 bytes. <see cref="Salt"/> keeps the op's random numbers its
/// own. <see cref="Table"/> and <see cref="TableCount"/> point into <see cref="ParticleProgram.Tables"/> for an op with
/// stops or corners, and <see cref="A"/> and <see cref="B"/> hold its settings.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct ParticleOp
{
    public ParticleOpCode Code;
    public uint Salt;
    public uint Table;
    public uint TableCount;
    public Vector4 A;
    public Vector4 B;
}

/// <summary>A simulated emitter compiled for the GPU: its ops by stage, the tables they read, and its settings.</summary>
public sealed class ParticleProgram
{
    public required ParticleOp[] Spawn { get; init; }

    public required ParticleOp[] Update { get; init; }

    public required ParticleOp[] Write { get; init; }

    /// <summary>Gradient and opacity stops, easing curves and triangle corners, which ops point into.</summary>
    public required Vector4[] Tables { get; init; }

    public required ParticleProgramSettings Settings { get; init; }

    /// <summary>Seconds from the start until the last particle has gone; endless for a rate.</summary>
    public required float Duration { get; init; }

    /// <summary>
    /// The emitters this one starts particles in when its particles hit something or die, one for each event at most:
    /// each starts PerEvent particles where one of this emitter's particles has the event On.
    /// </summary>
    public (ParticleProgram Program, int PerEvent, ParticleEvent On)[] Children { get; init; } = [];
}

/// <summary>What a simulated particle hands on to another emitter.</summary>
public enum ParticleEvent
{
    /// <summary>It ran into the floor or the scene hard enough to bounce, stick or die.</summary>
    Hit,

    /// <summary>It came to the end of its life or died on a hit.</summary>
    Death,
}

/// <param name="Count">How many particles are alive at most, and so how many slots the emitter's pool has.</param>
/// <param name="Seed">Mixed with the seed of each key the emitter is drawn with, so two emitters don't match.</param>
public readonly record struct ParticleProgramSettings(
    int Count, float Lifetime, float LifetimeSpread, uint Seed, ParticleBirth Birth, ParticleSpriteSettings Sprite);

public enum ParticleBirthKind
{
    /// <summary>All at once at the start.</summary>
    Burst,

    /// <summary>Spread evenly over <see cref="ParticleBirth.A"/> seconds.</summary>
    Over,

    /// <summary><see cref="ParticleBirth.A"/> bursts, <see cref="ParticleBirth.B"/> seconds apart.</summary>
    Pulses,

    /// <summary><see cref="ParticleBirth.A"/> a second, for as long as the emitter is drawn.</summary>
    Rate,
}

/// <summary>When a simulated emitter's particles are born.</summary>
public readonly record struct ParticleBirth(ParticleBirthKind Kind, float A, float B)
{
    /// <summary>
    /// How many particles are born before this many seconds from the start. A particle's number is its place in that
    /// order, so the ones born in a step are the numbers from the count before it to the count after it. Particles
    /// spread over a time are counted at the start of their share of it.
    /// </summary>
    public long BirthsBefore(float time, int count)
    {
        if (!(time > 0f))
        {
            return 0;
        }

        return Kind switch
        {
            ParticleBirthKind.Burst => count,
            ParticleBirthKind.Pulses => PulsesBefore(time, count),
            ParticleBirthKind.Over => Math.Min(FirstAtOrAfter(time, count), count),
            _ => FirstAtOrAfter(time, count),
        };
    }

    private long PulsesBefore(float time, int count)
    {
        int times = (int)A;
        long pulses = 0;
        while (pulses < times && pulses * B < time)
        {
            pulses++;
        }

        return pulses * (count / times) + Math.Min(pulses, count % times);
    }

    /// <summary>The number of the first particle born at or after the time, counted the way the CPU works out each birth.</summary>
    private long FirstAtOrAfter(float time, int count)
    {
        long guess = (long)Math.Ceiling(Kind == ParticleBirthKind.Over ? (double)time * count / A : (double)time * A);
        while (guess > 0 && BirthOf(guess - 1, count) >= time)
        {
            guess--;
        }

        while (BirthOf(guess, count) < time)
        {
            guess++;
        }

        return guess;
    }

    private float BirthOf(long number, int count) => Kind == ParticleBirthKind.Over ? A * number / count : number / A;
}

/// <summary>
/// What a simulated emitter's sprite draws with: the same flags and frames a <see cref="Particle"/> carries. A
/// <see cref="Texture"/> of zero draws the default soft puff.
/// </summary>
public readonly record struct ParticleSpriteSettings
{
    /// <summary>The texture's index plus one, as <see cref="Particle.SpriteIndex"/>.</summary>
    public int Texture { get; init; }

    public int Generation { get; init; }

    /// <summary>Any of the flags on <see cref="Particle.SpriteFlags"/>.</summary>
    public int Flags { get; init; }

    /// <summary>The flipbook's frames across and down. One by one is the whole texture.</summary>
    public int Columns { get; init; }

    public int Rows { get; init; }

    /// <summary>Frames a second, or zero to play the flipbook once over each particle's life.</summary>
    public float FramesPerSecond { get; init; }

    /// <summary>Each particle shows one frame picked at random, all its life.</summary>
    public bool PickOne { get; init; }

    /// <summary>Seconds of travel to stretch each particle along, or zero for none.</summary>
    public float StretchSeconds { get; init; }

    /// <summary>The angle every particle starts at, or NaN for each its own.</summary>
    public float StartAngle { get; init; }
}
