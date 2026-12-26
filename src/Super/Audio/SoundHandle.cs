using System.Numerics;

namespace Super;

/// <summary>
/// A looping sound <see cref="Audio.Start"/> started, to stop, move or turn up and down later. The default handle,
/// one already stopped, and one <see cref="Audio.Start"/> couldn't start ignore every call.
/// </summary>
public readonly record struct SoundHandle
{
    // The loops the sound plays among. The default handle has none.
    private readonly AudioLoops? _loops;

    // A loop's id is never 0: its use count starts at 1 and sits above the slot.
    private readonly int _voice;

    // What the sound was started with, as a move tells the mixer again how much the pitch follows it.
    private readonly float _doppler;

    internal SoundHandle(AudioLoops loops, int voice, float doppler)
    {
        _loops = loops;
        _voice = voice;
        _doppler = doppler;
    }

    /// <summary>True for the default handle and for a sound that couldn't start, because every loop id was taken.</summary>
    public bool IsNone => _voice <= 0;

    /// <summary>
    /// Whether the sound still plays. False once it's stopped, though it's still fading out, and false when the
    /// voice limit dropped it for louder sounds: stop it and start it again to bring it back.
    /// </summary>
    public bool IsPlaying => _loops?.IsPlaying(_voice) ?? false;

    /// <summary>Fades the sound out and lets it go. The handle does nothing from then on.</summary>
    public void Stop(float fadeSeconds = AudioLoops.FadeOutSeconds) => _loops?.Stop(_voice, fadeSeconds);

    /// <summary>
    /// Moves a placed sound. Give how fast it moves, in metres a second, for its pitch to follow the Doppler effect
    /// by as much as it was started with. A flat sound stays flat.
    /// </summary>
    public void Move(Vector3 at, Vector3 velocity = default) => _loops?.Move(_voice, at, velocity, _doppler);

    /// <summary>Fades the sound to a new volume.</summary>
    public void Volume(float volume, float fadeSeconds = AudioLoops.FadeInSeconds) => _loops?.ChangeVolume(_voice, volume, fadeSeconds);
}
