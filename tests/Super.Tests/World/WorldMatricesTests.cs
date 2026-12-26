using System.Numerics;
using Super.Tests.Animation;

namespace Super.Tests;

public class WorldMatricesTests
{
    private enum Stance { Move }

    private readonly World _world = new();

    [Fact]
    public void A_child_counts_from_its_parent()
    {
        var parent = _world.Spawn(Transform.At(new Vector3(1f, 0f, 0f)));
        var child = _world.Spawn(Transform.At(new Vector3(0f, 2f, 0f)), new Parent(parent));

        Assert.Equal(new Vector3(1f, 2f, 0f), _world.WorldPosition(child));
    }

    [Fact]
    public void A_rotated_parent_turns_its_child()
    {
        var quarter = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);
        var parent = _world.Spawn(new Transform(Vector3.Zero, quarter, Vector3.One));
        var child = _world.Spawn(Transform.At(new Vector3(1f, 0f, 0f)), new Parent(parent));

        var position = _world.WorldPosition(child);

        // A quarter turn round y takes +x to -z.
        Assert.Equal(0f, position.X, 1e-5f);
        Assert.Equal(0f, position.Y, 1e-5f);
        Assert.Equal(-1f, position.Z, 1e-5f);
    }

    [Fact]
    public void An_entity_with_no_transform_is_at_the_origin()
    {
        var entity = _world.Spawn(new Hidden());

        Assert.Equal(Matrix4x4.Identity, _world.WorldMatrix(entity));
    }

    [Fact]
    public void It_is_where_the_entity_is_now_and_not_between_ticks()
    {
        var entity = _world.Spawn(Transform.At(Vector3.Zero));
        LastTicks.Remember(_world);
        _world.Get<Transform>(entity) = Transform.At(new Vector3(4f, 0f, 0f));

        Assert.Equal(new Vector3(4f, 0f, 0f), _world.WorldPosition(entity));
    }

    [Fact]
    public void A_joint_is_placed_by_its_entity()
    {
        // The rig's child joint is one unit above its root.
        var rig = TestRig.Rig();
        var animator = new AnimationController<Stance, Stance>(rig).State(Stance.Move, rig.Clip("move")).Start(Stance.Move);
        var fighter = _world.Spawn(Transform.At(new Vector3(10f, 0f, 0f)), new Animated(animator), new Model(ModelRef.Cube));

        Assert.Equal(new Vector3(10f, 1f, 0f), _world.JointMatrix(fighter, TestRig.Child).Translation);
    }

    [Fact]
    public void JointMatrix_says_which_entity_is_not_animated()
    {
        var crate = _world.Spawn(Transform.At(Vector3.Zero));

        var error = Assert.Throws<InvalidOperationException>(() => _world.JointMatrix(crate, "hand"));

        Assert.Equal($"Entity {crate.Id} isn't Animated or Posed, so it has no joint called hand.", error.Message);
    }

    [Fact]
    public void JointMatrix_throws_for_a_joint_the_rig_lacks()
    {
        var rig = TestRig.Rig();
        var animator = new AnimationController<Stance, Stance>(rig).State(Stance.Move, rig.Clip("move")).Start(Stance.Move);
        var fighter = _world.Spawn(Transform.At(Vector3.Zero), new Animated(animator), new Model(ModelRef.Cube));

        var error = Assert.Throws<ArgumentException>(() => _world.JointMatrix(fighter, "tail"));

        Assert.Contains("tail", error.Message);
        Assert.Contains($"entity {fighter.Id}", error.Message, StringComparison.OrdinalIgnoreCase);
    }
}
