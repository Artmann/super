namespace Super.Physics;

/// <summary>
/// Stops a camera's arm at the world's walls: it sweeps a ball along the arm and gives where it first touches a
/// collider that can't be pushed: not a dynamic <see cref="Body"/> and not a <see cref="Character"/>. So the player,
/// and a crate they push, never pull the camera in. Triggers are skipped, as in every cast.
/// </summary>
internal sealed class PhysicsCameraObstacles(Physics physics, World world) : ICameraObstacles
{
    /// <summary>The ball's radius, in metres: how far the camera's middle keeps from a wall it's pushed against.</summary>
    internal const float Radius = 0.3f;

    private readonly List<ShapeHit> _hits = [];

    public float? Distance(Ray arm, float length)
    {
        physics.Queries.ShapeCastAll(Collider.Ball(Radius), arm.Origin, arm.Direction, _hits, length);
        foreach (var hit in _hits)
        {
            bool pushed = world.Has<Body>(hit.Entity) && world.Get<Body>(hit.Entity).Kind == BodyKind.Dynamic;
            if (!pushed && !world.Has<Character>(hit.Entity))
            {
                return hit.Distance;
            }
        }

        return null;
    }
}
