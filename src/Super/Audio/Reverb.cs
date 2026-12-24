using System.Globalization;

namespace Super;

/// <summary>
/// What a space sounds like: how long its echoes ring and how far apart its walls feel. Start from <see cref="Room"/>,
/// <see cref="Hall"/>, <see cref="Cave"/> or <see cref="Forest"/> and change it with <c>with</c>. Use it on a named bus
/// with <see cref="AudioMix.ReverbBus"/>, or round a place with a <see cref="ReverbZone"/>.
/// </summary>
public sealed record Reverb
{
    /// <summary>How long the echoes take to fade by 60 dB, to a thousandth, in seconds: 0.1 to 20.</summary>
    public float Decay { get; init; } = 1.5f;

    /// <summary>How big the space is, from 0 (a cupboard) to 1 (a cathedral). It sets how far apart the echoes come.</summary>
    public float Size { get; init; } = 0.5f;

    /// <summary>How much faster the high notes die, from 0 (bare tiles) to 1 (thick carpet).</summary>
    public float Damping { get; init; } = 0.5f;

    /// <summary>The gap before the first echo, in seconds: 0 to 0.25.</summary>
    public float PreDelay { get; init; } = 0.02f;

    /// <summary>How loud the echoes are. At 1 they're about as loud as the sound itself.</summary>
    public float Level { get; init; } = 0.4f;

    /// <summary>A small wooden room.</summary>
    public static Reverb Room { get; } = new() { Decay = 0.5f, Size = 0.2f, Damping = 0.6f, PreDelay = 0.005f, Level = 0.35f };

    /// <summary>A large stone hall.</summary>
    public static Reverb Hall { get; } = new() { Decay = 2.4f, Size = 0.8f, Damping = 0.45f, PreDelay = 0.03f, Level = 0.4f };

    /// <summary>A cave with wet walls.</summary>
    public static Reverb Cave { get; } = new() { Decay = 3.2f, Size = 1f, Damping = 0.25f, PreDelay = 0.045f, Level = 0.55f };

    /// <summary>Open ground among trees: a short, dull answer from a way off.</summary>
    public static Reverb Forest { get; } = new() { Decay = 0.9f, Size = 1f, Damping = 0.85f, PreDelay = 0.06f, Level = 0.18f };

    internal void Check(string name)
    {
        CheckRange(name, nameof(Decay), Decay, 0.1f, 20);
        CheckRange(name, nameof(Size), Size, 0, 1);
        CheckRange(name, nameof(Damping), Damping, 0, 1);
        CheckRange(name, nameof(PreDelay), PreDelay, 0, 0.25f);
        CheckRange(name, nameof(Level), Level, 0, 4);
    }

    private static void CheckRange(string name, string field, float value, float least, float most)
    {
        if (!(value >= least && value <= most))
        {
            throw new ArgumentOutOfRangeException(name, value, string.Create(CultureInfo.InvariantCulture, $"A reverb's {field} must be from {least} to {most}, not {value}."));
        }
    }
}
