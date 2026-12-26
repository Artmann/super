namespace Super;

/// <summary>
/// The steps the loop takes after a game's Update, in the order they run, for the pieces that move by themselves.
/// Each <see cref="ITickHook"/> hears every phase once a tick. Animators, bursts, state and scene changes come after
/// the last one.
/// </summary>
public enum TickPhase
{
    /// <summary>Things that move by a rule of their own, such as along a tween or a spline.</summary>
    Movers,

    /// <summary>Characters, who walk once what they stand on and push against has moved.</summary>
    Characters,

    /// <summary>Camera rigs, which follow once everything they could be watching has moved.</summary>
    Rigs,
}
