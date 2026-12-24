using System.Numerics;

namespace Super.Physics;

/// <summary>
/// Muffles sounds behind colliders: it casts three rays from the listener, to the sound and to a point on each side of
/// it, and a sound is as blocked as the share of them that meet something. So one round a corner is partly muffled.
/// Hand it to <see cref="Audio.Occlude"/>.
/// </summary>
/// <param name="physics">The world to cast in.</param>
/// <param name="layers">
/// The layers that block sound, such as the walls and doors. Leave out the characters: a sound inside a collider on
/// these layers is always blocked by it.
/// </param>
/// <param name="spread">How far to each side of the sound the outer rays aim, in metres.</param>
public sealed class PhysicsOcclusion(Physics physics, uint layers, float spread = 0.5f) : IAudioOcclusion
{
    // The rays stop this far short, in metres, so the surface a sound lies on doesn't block it.
    private const float Short = 0.05f;

    public float Occlusion(Vector3 listener, Vector3 source)
    {
        // Level with the ground, so the floor under a sound at foot height isn't in the way.
        var side = Vector3.Cross(source - listener, Vector3.UnitY);
        float length = side.Length();
        side = length > 1e-4f ? side * (spread / length) : Vector3.UnitX * spread;
        return (Blocked(listener, source) + Blocked(listener, source - side) + Blocked(listener, source + side)) / 3f;
    }

    private float Blocked(Vector3 from, Vector3 to)
    {
        var way = to - from;
        float reach = way.Length() - Short;
        return reach > 0f && physics.Queries.Raycast(new Super.Ray(from, Vector3.Normalize(way)), reach, layers) is not null ? 1f : 0f;
    }
}
