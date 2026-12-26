namespace Super;

/// <summary>
/// A looping sound <see cref="Audio.Start"/> started, to stop, move or turn up and down later. The default handle,
/// one already stopped, and one <see cref="Audio.Start"/> couldn't start are ignored by every call.
/// </summary>
public readonly record struct SoundHandle
{
    internal SoundHandle(int voice, float doppler)
    {
        Voice = voice;
        Doppler = doppler;
    }

    /// <summary>True for the default handle and for a sound that couldn't start, because every loop id was taken.</summary>
    public bool IsNone => Voice <= 0;

    // A loop's id is never 0: its use count starts at 1 and sits above the slot.
    internal int Voice { get; }

    // What the sound was started with, as a move tells the mixer again how much the pitch follows it.
    internal float Doppler { get; }
}
