using System.ComponentModel;
using System.Numerics;

namespace Super.Physics;

/// <summary>
/// What a character with a <see cref="Jumper"/> means to do, so it walks by itself. Set it in Update, and each tick,
/// after Update, the character is walked as <see cref="PhysicsCharacters.Walk"/> would, by the tick's
/// <see cref="GameTime.DeltaSeconds"/>. Read <see cref="Last"/> the next Update for where that left it. A character
/// the game walked itself that tick isn't walked again, and one with <see cref="ByHand"/> never is.
/// </summary>
public record struct Walking
{
    /// <summary>The speed to walk at over the ground, in metres per second. Its Y is ignored.</summary>
    public Vector3 Velocity;

    /// <summary>Whether the jump button is down, as in <c>actions.Down(Control.Jump)</c>.</summary>
    public bool Jump;

    /// <summary>Where the last walk left it: whether it's on the ground, what it stands on and how fast it really moved.</summary>
    public CharacterMove Last;
}

/// <summary>How a scene file writes a <see cref="Walking"/>: what it means to do, and not what the last walk gave.</summary>
[WritesComponent(typeof(Walking))]
internal readonly record struct WalkingInFile(
    [Unit("m/s"), Description("The speed it walks at over the ground. Its Y is ignored.")] Vector3 Velocity = default,
    [Description("Whether it's holding jump.")] bool Jump = false)
    : IWrittenComponent
{
    public object ToComponent() => new Walking { Velocity = Velocity, Jump = Jump };

    public IWrittenComponent From(object component) => new WalkingInFile(((Walking)component).Velocity, ((Walking)component).Jump);
}
