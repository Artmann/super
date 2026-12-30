using System.Numerics;

namespace Super;

/// <summary>
/// An entity that a program on the link has hold of, so physics leaves its dynamic body where its <see cref="Transform"/>
/// puts it. Physics takes this off once the entity was let go of, and gives the body the speed it says.
/// </summary>
/// <param name="LetGo">Whether the program has let go and only physics hasn't seen that yet.</param>
/// <param name="Velocity">How fast it flies off once let go of, in the world's metres per second.</param>
/// <param name="Spin">How fast it turns then, as an axis whose length is radians per second.</param>
internal readonly record struct Held(bool LetGo = false, Vector3 Velocity = default, Vector3 Spin = default);
