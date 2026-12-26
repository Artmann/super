using System.Numerics;
using Rendition;

namespace Super.Tests.Animation;

public class PosedTests
{
    private enum Stance { Move }

    private readonly World _world = new();
    private readonly View _view = new();
    private readonly Rig _rig = TestRig.Rig();

    public PosedTests()
    {
        _view.Sources = (null, _world);
    }

    // The move clip slides the root 2 units a second along x, with the child joint one unit above it.
    private AnimationPose MoveAt(float seconds)
    {
        var pose = new AnimationPose(_rig);
        pose.Add(new PoseLayer(_rig.Clip("move").Index, seconds, Speed: 0f, Amount: 1f, Loops: false, Mask: null));
        return pose;
    }

    [Fact]
    public void A_posed_entity_puts_its_joint_where_the_pose_does()
    {
        var entity = _world.Spawn(Transform.At(new Vector3(10f, 0f, 0f)), new Posed(MoveAt(1f)), new Model(ModelRef.Cube));

        Assert.Equal(new Vector3(12f, 1f, 0f), _world.JointMatrix(entity, TestRig.Child).Translation);
    }

    [Fact]
    public void A_joint_moves_when_the_game_lays_the_pose_out_again()
    {
        var pose = MoveAt(1f);
        var entity = _world.Spawn(new Posed(pose));
        Assert.Equal(2f, _world.JointMatrix(entity, TestRig.Root).Translation.X);

        pose.Clear();
        Assert.Equal(Vector3.Zero, _world.JointMatrix(entity, TestRig.Root).Translation);
        pose.Add(new PoseLayer(_rig.Clip("move").Index, 2f, Speed: 0f, Amount: 1f, Loops: false, Mask: null));

        Assert.Equal(4f, _world.JointMatrix(entity, TestRig.Root).Translation.X);
    }

    [Fact]
    public void A_joint_the_game_sets_moves_a_posed_entitys_joint()
    {
        var pose = new AnimationPose(_rig);
        var entity = _world.Spawn(new Posed(pose));
        Assert.Equal(new Vector3(0f, 1f, 0f), _world.JointMatrix(entity, TestRig.Child).Translation);

        pose.Joints.Set(TestRig.Child, TestRig.ChildAt(3f));

        Assert.Equal(new Vector3(3f, 1f, 0f), _world.JointMatrix(entity, TestRig.Child).Translation);
    }

    [Fact]
    public void A_posed_entity_is_drawn_with_its_pose()
    {
        var pose = MoveAt(0f);
        var entity = _world.Spawn(new Posed(pose), new Model(ModelRef.Cube));
        _view.Begin(0f);
        WorldFrame.Describe(_view, _world);

        Assert.Same(pose, _view.Drawn.ToArray().Single(draw => draw.Key == entity.Id).Pose);
    }

    [Fact]
    public void A_posed_entity_gets_a_transform()
    {
        var entity = _world.Spawn(new Posed(MoveAt(0f)));

        Assert.Equal(Transform.Identity, _world.Get<Transform>(entity));
    }

    [Fact]
    public void A_posed_entity_with_no_model_draws_nothing()
    {
        _world.Spawn(new Posed(MoveAt(0f)));
        _view.Begin(0f);
        WorldFrame.Describe(_view, _world);

        Assert.Empty(_view.Drawn.ToArray());
    }

    [Fact]
    public void A_child_on_a_bone_follows_a_posed_parent()
    {
        var parent = _world.Spawn(Transform.At(new Vector3(10f, 0f, 0f)), new Posed(MoveAt(1f)), new Model(ModelRef.Cube));
        var sword = _world.Spawn(Transform.At(new Vector3(0f, 0f, 1f)), new Parent(parent, Bone: TestRig.Child));
        _view.Begin(0f);

        Assert.Equal(new Vector3(12f, 1f, 1f), _view.TransformOf(sword).Translation);
    }

    [Fact]
    public void Posed_and_Animated_together_throw()
    {
        var animator = new AnimationController<Stance, Stance>(_rig).State(Stance.Move, _rig.Clip("move")).Start(Stance.Move);
        var entity = _world.Spawn(new Posed(MoveAt(0f)), new Animated(animator), new Model(ModelRef.Cube));
        _view.Begin(0f);
        string message =
            $"Entity {entity.Id} is both Posed and Animated. Pick one: Animated for an animator that plays clips, or Posed for a pose the game builds.";

        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => _world.JointMatrix(entity, TestRig.Root)).Message);
        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => WorldFrame.Describe(_view, _world)).Message);
    }
}
