using System.Numerics;
using Super;

namespace Fox;

/// <summary>
/// A butterfly flitting ahead of the fox, drifting from side to side across its path and bobbing up and down. The fox
/// watches it, its neck and head sharing the turn. The back stays out of it, since it carries the front legs.
/// </summary>
public sealed class Butterfly
{
    private const float MaxLook = 1.1f; // About 60 degrees from where the clip has the head looking.

    private readonly World _world;
    private readonly Entity _entity;
    private readonly GazeTracker _gaze;
    private float _seconds;

    public Butterfly(World world, Rig rig)
    {
        _world = world;
        _entity = world.Spawn(Transform.At(Vector3.Zero, 0.06f), new Model(ModelRef.Cube, new Vector3(0.95f, 0.75f, 0.15f)));
        _gaze = new GazeTracker(new Gaze(rig, ["b_Neck_04", "b_Head_05"], weights: [0.4f, 0.6f]));
    }

    /// <summary>Flies on for <paramref name="seconds"/> ahead of the fox, which stands at <paramref name="fox"/>, and turns its head to watch.</summary>
    public void Fly(Animator animator, Matrix4x4 fox, float seconds)
    {
        _seconds += seconds;
        var inFox = new Vector3(
            0.7f * MathF.Sin(_seconds * 0.9f),
            0.65f + (0.12f * MathF.Sin(_seconds * 4f)),
            1.1f + (0.25f * MathF.Cos(_seconds * 0.6f)));
        _world.Get<Transform>(_entity).Position = Vector3.Transform(inFox, fox);
        _gaze.Track(animator.Pose, fox, _world.Get<Transform>(_entity).Position, seconds, maxAngle: MaxLook);
    }
}
