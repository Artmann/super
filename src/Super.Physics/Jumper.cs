using System.Numerics;

namespace Super.Physics;

/// <summary>
/// Gives a <see cref="Character"/> what a platform game's hero needs, for <see cref="PhysicsCharacters.Walk"/>: it
/// falls, jumps, hops lower when the button is let go early, can still jump just after walking off an edge, jumps
/// on landing when the button was pressed just before, and rides what it stands on. With the defaults a full jump rises about 1.9 metres and a hop about half a metre.
/// The character also climbs its <see cref="Character.StepHeight"/>, so it reaches ledges that much higher.
/// </summary>
/// <param name="JumpSpeed">How fast a jump leaves the ground, in metres per second.</param>
/// <param name="Gravity">How fast it speeds up falling, in metres per second each second.</param>
/// <param name="Forgiveness">A jump still works this many seconds after walking off an edge.</param>
/// <param name="ShortHop">How much of its rise is kept when the button is let go on the way up, from 0 to 1.</param>
/// <param name="Buffer">A press this many seconds before landing still jumps, as the feet touch.</param>
/// <param name="FallScale">
/// How many times <paramref name="Gravity"/> pulls on the way down. Above 1, a jump floats up and drops back quickly,
/// which feels more decisive than the same arc both ways.
/// </param>
[SceneComponent]
public record struct Jumper(
    float JumpSpeed = 9.5f,
    float Gravity = 24f,
    float Forgiveness = 0.12f,
    float ShortHop = 0.5f,
    float Buffer = 0.1f,
    float FallScale = 1f)
{
    /// <summary>How fast it's rising, in metres per second, and falling when below zero. Set it for a bounce pad.</summary>
    public float Rise;

    /// <summary>Seconds since it last stood on something, and 0 on the ground.</summary>
    public float AirTime;

    // How fast its ground moved at the last walk, which the next one adds to ride along.
    private Vector3 _carried;

    // The jump button at the last walk, to tell a press and a letting go. None before the first walk, so a button
    // already down then, such as the one that started the game, isn't a jump.
    private bool? _held;

    // It left the ground by jumping, so it can't jump again until it lands.
    private bool _jumped;

    // Seconds since the button was last pressed, kept until a jump uses the press. Infinite while there's none.
    private float _pressedAgo = float.PositiveInfinity;

    // The game re-armed it in the air, so the next press jumps wherever it is, until it lands.
    private bool _rearmed;

    /// <summary>A jumper with the defaults; without this, <c>new Jumper()</c> would be all zeros.</summary>
    public Jumper()
        : this(9.5f, 24f, 0.12f, 0.5f, 0.1f, 1f)
    {
    }

    /// <summary>The velocity to move at this tick: the walk, the fall or jump, and the ground's own speed.</summary>
    internal Vector3 Start(Vector3 walk, bool jump, float seconds)
    {
        bool pressed = jump && _held == false;
        bool released = !jump && _held == true;
        _held = jump;
        _pressedAgo = pressed ? 0f : _pressedAgo + seconds;
        Rise -= Gravity * (Rise > 0f ? 1f : FallScale) * seconds;
        if (CanJump && _pressedAgo <= MathF.Max(Buffer, 0f))
        {
            // A press from before landing that's been let go since was a tap, so it hops.
            Rise = jump ? JumpSpeed : JumpSpeed * ShortHop;
            _jumped = true;
            _pressedAgo = float.PositiveInfinity;
        }
        else if (released && Rise > 0f)
        {
            Rise *= ShortHop;
        }

        return new Vector3(walk.X, Rise, walk.Z) + _carried;
    }

    /// <summary>
    /// Whether a press would jump now: it stands, or has only just left the ground without jumping, or was re-armed
    /// with <see cref="Rearm"/>.
    /// </summary>
    public readonly bool CanJump => !_jumped && (_rearmed || AirTime <= Forgiveness);

    /// <summary>Whether it left the ground by jumping and hasn't landed since.</summary>
    public readonly bool Jumped => _jumped;

    /// <summary>Seconds since the button was last pressed, until a jump uses the press. Infinite when there's none waiting.</summary>
    public readonly float PressedAgo => _pressedAgo;

    /// <summary>
    /// Lets the next press jump again, in the air too, for a double jump or a jump off a wall. It lasts until that jump
    /// or until it lands. Call it on the component in the world: <c>world.Get&lt;Jumper&gt;(hero).Rearm()</c>.
    /// </summary>
    public void Rearm()
    {
        _jumped = false;
        _rearmed = true;
    }

    /// <summary>Takes in where the move left it: what it really rose at, and whether it stands.</summary>
    internal void Finish(in CharacterMove move, float seconds)
    {
        Rise = move.Grounded ? 0f : move.Velocity.Y - _carried.Y;
        AirTime = move.Grounded ? 0f : AirTime + seconds;
        _jumped &= !move.Grounded;
        _rearmed &= !move.Grounded;
        _carried = move.GroundVelocity;
    }
}
