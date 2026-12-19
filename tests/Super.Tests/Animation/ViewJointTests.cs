using System.Numerics;
using Rendition;

namespace Super.Tests.Animation;

public class ViewJointTests
{
    private enum Stance { Move }

    private readonly View _view = new();

    // The rig's Move clip slides the root 2 units a second along x, with the child joint one unit above it.
    private static Animator Mover()
    {
        var rig = TestRig.Rig();
        return new AnimationController<Stance, Stance>(rig).State(Stance.Move, rig.Clip("move")).Start(Stance.Move);
    }

    [Fact]
    public void A_joint_is_where_the_frame_draws_it_between_ticks()
    {
        var animator = Mover();

        // Half way to the next half-second tick is a quarter second past it, where the root has slid 0.5.
        _view.Begin(0.5f, tick: 1, tickSeconds: 0.5f);

        Assert.Equal(new Vector3(0.5f, 1f, 0f), _view.Joint(animator, TestRig.Child).Translation);
    }

    [Fact]
    public void A_joint_moves_with_the_time_scale()
    {
        var animator = Mover();

        // At half speed, a quarter second past the tick shows an eighth of a second of the clip: 0.25 along x.
        _view.Begin(0.5f, tick: 1, tickSeconds: 0.5f, timeScale: 0.5f);

        Assert.Equal(0.25f, _view.Joint(animator, TestRig.Root).Translation.X, 1e-5f);
    }

    [Fact]
    public void A_socket_by_name_sits_at_its_offset_in_metres()
    {
        // TestRig's two joints under a root that scales the model to a hundredth, with a grip 0.2 metres up the child
        // joint, turned a quarter about y.
        var plain = TestRig.Skeleton();
        var scaled = new Skeleton(plain.Names, plain.Parents, plain.Rest, plain.InverseBind, Matrix4x4.CreateScale(0.01f))
            .WithSockets([new Socket("grip", 1, new Vector3(0f, 0.2f, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f))]);
        var rig = new Rig(scaled, [TestRig.Idle()]);
        var animator = new AnimationController<Stance, Stance>(rig).State(Stance.Move, rig.Clip("idle")).Start(Stance.Move);
        _view.Begin(0f);

        // The child joint is 1 unit up, a hundredth of a metre, and the grip 0.2 metres above it. The quarter turn
        // takes the grip's x axis onto -z, and its length stays 1.
        var grip = _view.Joint(animator, "grip");

        Assert.Equal(0.21f, grip.Translation.Y, 1e-5f);
        Assert.Equal(new Vector3(0f, 0f, -1f), Vector3.Round(new Vector3(grip.M11, grip.M12, grip.M13)));
    }

    [Fact]
    public void A_name_the_rig_lacks_throws_with_its_joints()
    {
        var animator = Mover();
        _view.Begin(0f);

        var error = Assert.Throws<ArgumentException>(() => _view.Joint(animator, "hand_l"));

        Assert.StartsWith("The rig has no joint or socket called hand_l. It has: root, child.", error.Message);
        Assert.Equal("name", error.ParamName);
    }
}
