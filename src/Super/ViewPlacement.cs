using System.Numerics;

namespace Super;

/// <summary>Where and when things are drawn this frame, between the last two ticks.</summary>
public static class ViewPlacement
{
    /// <summary>
    /// Blends between a thing's transform on the last two ticks, which keeps motion
    /// smooth at any frame rate. It suits small steps, not whole turns in one tick.
    /// </summary>
    public static Matrix4x4 Smooth(this View view, in Matrix4x4 previous, in Matrix4x4 current) =>
        Matrix4x4.Lerp(previous, current, view.Blend);

    /// <summary>
    /// Where an entity is drawn this frame: its matrix in the world, between its last two ticks and following its
    /// parents, as its model is drawn. Use it to put frame-only things, such as a hand-drawn glow, on an entity.
    /// </summary>
    public static Matrix4x4 TransformOf(this View view, Entity entity)
    {
        var world = view.Sources.World ?? throw new InvalidOperationException("This view draws no world.");
        if (!world.IsAlive(entity) || !world.Has<Transform>(entity))
        {
            throw new InvalidOperationException($"Entity {entity.Id} has no Transform.");
        }

        return WorldFrame.WorldMatrix(world, entity, view.Blend, view.Clock.PoseAhead);
    }

    /// <summary>
    /// Where a joint or socket of an animated character is in its model, as this frame draws it: between ticks, like
    /// <see cref="View.Model(int, Animator, Matrix4x4, in ModelOptions)"/>. Multiply by the transform the character is
    /// drawn with to hold something in its hand that doesn't trail it. <see cref="Animator.Joint(string)"/> gives the
    /// joint as of the tick, for gameplay. Throws, listing the joints and sockets, when the rig has neither by that name.
    /// </summary>
    public static Matrix4x4 Joint(this View view, Animator animator, string name) => animator.Joint(name, view.Clock.PoseAhead);

    /// <summary>
    /// How long ago something happened, given the <see cref="GameTime.Tick"/> your Update
    /// saved at that moment. It's worked out from game time, so it needs no memory.
    /// </summary>
    public static float SecondsSince(this View view, long tick) => view.Clock.SecondsSince(tick);
}
