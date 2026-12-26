using System.Numerics;

namespace Super;

/// <summary>
/// Where an entity is in the world as of the last tick, for Update. <see cref="ViewPlacement.TransformOf"/> gives
/// the same between ticks, for Draw.
/// </summary>
public static class WorldMatrices
{
    /// <summary>
    /// An entity's matrix in the world, following its parents and the bones they name, as of the last tick. An entity
    /// with no <see cref="Transform"/>, or one that's gone, is at the origin.
    /// </summary>
    public static Matrix4x4 WorldMatrix(this World world, Entity entity) => WorldFrame.WorldMatrix(world, entity, blend: 1f);

    /// <summary>Where an entity is in the world as of the last tick: the translation of its <see cref="WorldMatrix"/>.</summary>
    public static Vector3 WorldPosition(this World world, Entity entity) => world.WorldMatrix(entity).Translation;

    /// <summary>
    /// Where a joint or socket of an <see cref="Animated"/> entity is in the world, as of the last tick. Throws,
    /// listing the joints and sockets, when the rig has neither by that name.
    /// </summary>
    public static Matrix4x4 JointMatrix(this World world, Entity entity, string joint)
    {
        if (!world.IsAlive(entity) || !world.Has<Animated>(entity))
        {
            throw new InvalidOperationException($"Entity {entity.Id} isn't Animated, so it has no joint called {joint}.");
        }

        var animator = world.Get<Animated>(entity).Value;
        var inModel = animator.Joints.Named(joint, null)
            ?? throw new ArgumentException(
                $"Entity {entity.Id}'s rig has no joint or socket called {joint}. {AnimatorJoints.Choices(animator.Rig.Skeleton)}",
                nameof(joint));
        return inModel * world.WorldMatrix(entity);
    }
}
