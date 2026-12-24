using System.Numerics;

namespace Super;

/// <summary>Game thread: the camera as the ear of the game, and how blocked the way from each placed sound to it is.</summary>
internal sealed class AudioListener(AudioCommands commands)
{
    private HeardMotion _motion;

    public SoundPaths Paths { get; } = new();

    /// <summary>
    /// Sends the camera with how fast it moved up to <paramref name="now"/> (the time on screen, in seconds), and the
    /// time scale.
    /// </summary>
    public void EndFrame(Camera camera, float scale, double now)
    {
        Vector3 velocity = _motion.Update(camera.Position, now);
        Paths.Update(camera.Position, now);
        commands.Push(new AudioCommand
        {
            Kind = AudioCommandKind.Listener,
            Position = camera.Position,
            Forward = camera.Target - camera.Position,
            Velocity = velocity,
        });
        commands.Push(new AudioCommand { Kind = AudioCommandKind.WorldRate, Value = scale });
    }
}
