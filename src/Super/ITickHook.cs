namespace Super;

/// <summary>
/// Something the game loop tells around each Update. Register one as a service to do work every tick: bookkeeping
/// before Update, like remembering where things were so frames can blend, or moving things after it.
/// </summary>
public interface ITickHook
{
    /// <summary>Runs once per tick, before the game's Update.</summary>
    void BeforeUpdate()
    {
    }

    /// <summary>
    /// Runs once per tick for each <see cref="TickPhase"/>, in their order, straight after the game's Update and
    /// before animators and bursts advance. Hooks hear a phase in the order they were registered.
    /// </summary>
    void AfterUpdate(TickPhase phase)
    {
    }
}
