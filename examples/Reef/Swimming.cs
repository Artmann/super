using System.Numerics;
using Super;

namespace Reef;

/// <summary>
/// How fish move once <see cref="Boids"/> has steered them: steps over whole arrays of fish, each changing only the
/// spans it takes to write.
/// </summary>
internal static class Swimming
{
    private const float MaxTurn = 7f; // Metres per second per second.
    private const float StrokesPerMetre = 2.4f;

    /// <summary>Turns each fish by its push, no harder than <see cref="MaxTurn"/>, and keeps it within its species' speeds.</summary>
    public static void Turn(
        Span<Velocity> velocities, ReadOnlySpan<Vector3> pushes, ReadOnlySpan<Fish> fish, IReadOnlyList<Species> kinds, float seconds)
    {
        for (int i = 0; i < velocities.Length; i++)
        {
            var species = kinds[fish[i].Species];
            var push = pushes[i];
            float length = push.Length();
            if (length > MaxTurn)
            {
                push *= MaxTurn / length;
            }

            var velocity = velocities[i].Value + push * seconds;
            float speed = velocity.Length();
            float limited = Math.Clamp(speed, species.MinSpeed, species.MaxSpeed);
            velocities[i].Value = speed > 0f ? velocity * (limited / speed) : Vector3.UnitZ * limited;
        }
    }

    /// <summary>Moves each fish on, inside the reef, facing the way it swims.</summary>
    public static void Glide(Span<Transform> transforms, ReadOnlySpan<Velocity> velocities, ReefBounds bounds, float seconds)
    {
        for (int i = 0; i < transforms.Length; i++)
        {
            var velocity = velocities[i].Value;
            var position = bounds.Keep(transforms[i].Position + velocity * seconds);
            transforms[i] = Transform.Facing(position, velocity, transforms[i].Scale.X);
        }
    }

    /// <summary>Beats each fish's tail in step with how far it swims for its length.</summary>
    public static void Stroke(
        Span<Swim> swims, ReadOnlySpan<Velocity> velocities, ReadOnlySpan<Fish> fish, IReadOnlyList<Species> kinds, float seconds)
    {
        for (int i = 0; i < swims.Length; i++)
        {
            swims[i].Phase += velocities[i].Value.Length() * seconds * StrokesPerMetre / kinds[fish[i].Species].Length;
        }
    }
}
