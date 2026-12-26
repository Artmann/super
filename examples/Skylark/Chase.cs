using System.Numerics;
using Super;

namespace SkylarkExample;

/// <summary>The camera, on an arm behind the bird, turned with the mouse or the right stick.</summary>
public sealed class Chase(Actions<Control> actions)
{
    // It keeps real time, so the arm still eases out while the game is paused or slowed.
    private readonly BoomCamera _boom = new() { Length = 10f, Pitch = 0.45f, Pivot = new Vector3(0f, 1f, 0f), KeepsRealTime = true };

    /// <summary>Spawns the camera into a scene, behind <paramref name="bird"/>.</summary>
    public void Build(Scene scene, Entity bird, Vector3 start)
    {
        _boom.Yaw = 0f;
        _boom.Pitch = 0.45f;
        _boom.Jump();
        _boom.Update(start, 0f);

        // With a target, the arm follows the bird by itself each tick, after the bird and the lifts have moved,
        // and shortens at the islands, which physics knows.
        scene.Spawn(new OnRig(_boom) { Target = bird });
    }

    /// <summary>Turns the move stick into a direction on the ground, so up on the stick is away from the camera.</summary>
    public Vector3 Walk(Vector2 stick) => _boom.Walk(stick);

    /// <summary>Stops the camera sliding after the bird when it's put back home.</summary>
    public void Jump() => _boom.Jump();

    /// <summary>Turns the arm by the look stick. Call it once a tick.</summary>
    public void Turn() => _boom.Turn(actions.Vector(Control.Look));
}
