using System.Numerics;
using JoltPhysicsSharp;

namespace Super.Physics;

/// <summary>
/// Stops the dynamic bodies of <see cref="Held"/> entities, so only their Transforms move them, and sets them going
/// again once they're let go of. The body stays the same one, so its joints stay as they were made.
/// </summary>
internal sealed class HeldBodies(World world, PhysicsSystem system) : IDisposable
{
    // Made the first time something held is moved, as most games never have that.
    private AnyBroadPhaseLayer? _anywhere;
    private QueryFilters.QueryLayerFilter? _anything;

    /// <summary>
    /// Wakes what rests on or against a held body that's about to move. Something asleep would otherwise stay where it
    /// is, in the air. Called before a sync moves the bodies.
    /// </summary>
    public void WakeAround(BodySync bodies)
    {
        foreach (var row in world.Query<Held, Transform>())
        {
            if (!bodies.TryGet(row.Entity, out var tracked) || tracked.Settings.Kind != BodyKind.Dynamic
                || (tracked.Position == row.Second.Position && tracked.Rotation == row.Second.Rotation))
            {
                continue;
            }

            var margin = new Vector3(0.05f);
            tracked.Handle.GetWorldSpaceBounds(out var bounds);
            var around = new BoundingBox(bounds.Min - margin, bounds.Max + margin);
            system.BodyInterface.ActivateBodiesInAABox(in around, _anywhere ??= new AnyBroadPhaseLayer(), _anything ??= new QueryFilters.QueryLayerFilter());
        }
    }

    /// <summary>Holds and lets go of what was asked for since the last sync. Called once each entity has its body.</summary>
    public void Sync(BodySync bodies)
    {
        // What's taken off here goes when the query ends.
        foreach (var row in world.Query<Held>())
        {
            var held = row.First;
            if (bodies.TryGet(row.Entity, out var found) && found.Settings.Kind == BodyKind.Dynamic)
            {
                ref var tracked = ref bodies.Find(row.Entity);
                if (held.LetGo)
                {
                    Move(ref tracked, MotionType.Dynamic, held.Velocity, held.Spin);
                }
                else if (!tracked.Held)
                {
                    Move(ref tracked, MotionType.Kinematic, Vector3.Zero, Vector3.Zero);
                }
            }

            if (held.LetGo)
            {
                world.Remove<Held>(row.Entity);
            }
        }
    }

    public void Dispose()
    {
        _anywhere?.Dispose();
        _anything?.Dispose();
    }

    private void Move(ref TrackedBody tracked, MotionType motion, Vector3 velocity, Vector3 spin)
    {
        var jolt = system.BodyInterface;
        jolt.SetMotionType(in tracked.Body, motion, Activation.Activate);
        jolt.SetLinearAndAngularVelocity(in tracked.Body, in velocity, in spin);
        tracked.Held = motion == MotionType.Kinematic;
    }

    private sealed class AnyBroadPhaseLayer : BroadPhaseLayerFilter
    {
        protected override bool ShouldCollide(BroadPhaseLayer layer) => true;
    }
}
