using System.Numerics;

namespace Super;

/// <summary>
/// Makes an entity the camera a <see cref="CameraRig"/> shows, so the game only steps the rig:
/// <c>scene.Spawn(new OnRig(boom))</c>. After each tick the entity's <see cref="Camera"/> becomes the rig's
/// <see cref="CameraRig.Current"/>, blended between ticks like any camera entity, and the tick after a
/// <see cref="CameraRig.Jump"/> it cuts instead of swinging. Until the rig's first update the camera is a plain
/// one looking at the middle of the world, so update the rig once before, or in the tick, the entity is spawned.
/// <para>
/// With a <see cref="Target"/> the rig needs no call at all: <c>new OnRig(boom) { Target = player }</c>. Each tick,
/// after Update and after everything that moves by itself, the rig follows where the target is in the world. A rig
/// the game updated itself that tick is left as the game put it, and so is one on an entity with <see cref="ByHand"/>.
/// </para>
/// </summary>
/// <param name="Rig">The rig to show. Keep it in your game, and call its Update once a tick unless it has a target.</param>
[SceneComponent]
public readonly record struct OnRig(CameraRig Rig)
{
    /// <summary>The entity the rig follows by itself. With none, or once it's destroyed, the rig stays where it is.</summary>
    public Entity? Target { get; init; }
}

/// <summary>Steps every <see cref="OnRig"/> that has a target, in the loop's <see cref="TickPhase.Rigs"/> phase.</summary>
/// <param name="obstacles">What stops a camera's arm, when a service such as Super.Physics registered one.</param>
internal sealed class WorldRigSteps(World world, GameTime time, ICameraObstacles? obstacles = null) : ITickHook
{
    public void BeforeUpdate()
    {
        if (world.Archetypes.TypeIdOrMissing<OnRig>() < 0)
        {
            return;
        }

        // From here on, a rig that shows a camera was updated by the game this tick.
        foreach (var row in world.Query<OnRig>())
        {
            row.First.Rig.Stepped = false;
        }
    }

    public void AfterUpdate(TickPhase phase)
    {
        if (phase != TickPhase.Rigs || world.Archetypes.TypeIdOrMissing<OnRig>() < 0)
        {
            return;
        }

        foreach (var row in world.Query<OnRig>().Without<ByHand>())
        {
            var rig = row.First.Rig;
            if (row.First.Target is not { } target || rig.Stepped || !world.IsAlive(target) || !world.Has<Transform>(target))
            {
                continue;
            }

            rig.Follow(world.WorldPosition(target), rig.KeepsRealTime ? time.TickSeconds : time.DeltaSeconds, obstacles);
        }
    }
}

/// <summary>Copies every <see cref="OnRig"/>'s rig to its entity's camera.</summary>
internal static class WorldRigs
{
    /// <summary>What an entity on a rig shows before the rig's first update.</summary>
    public static readonly Camera Unplaced = new(new Vector3(0f, 5f, 8f), Vector3.Zero);

    /// <summary>
    /// Writes each placed rig's camera to its entity, cutting when the rig was just put in place. The game loop calls
    /// it at the end of each tick, after a scene change, so a camera built with a scene shows on its first frame.
    /// </summary>
    public static void Show(World world)
    {
        if (world.Archetypes.TypeIdOrMissing<OnRig>() < 0)
        {
            return;
        }

        foreach (var row in world.Query<OnRig, Camera, LastCamera>())
        {
            var rig = row.First.Rig;
            ArgumentNullException.ThrowIfNull(rig);
            if (!rig.Placed)
            {
                continue;
            }

            row.Second = rig.Current;
            if (rig.Cut)
            {
                row.Third.Previous = rig.Current;
                row.Third.HasPrevious = true;
            }
        }
    }
}
