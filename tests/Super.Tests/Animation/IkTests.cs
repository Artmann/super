using System.Numerics;
using Rendition;
using Super.Terrain;

namespace Super.Tests.Animation;

public sealed class IkTests
{
    private static AnimationPose Line()
    {
        var next = JointPose.Identity with { Position = Vector3.UnitX };
        return new AnimationPose(new Rig(new Skeleton(["a", "b", "c", "d"], [-1, 0, 1, 2],
            [JointPose.Identity, next, next, next], [.. Enumerable.Repeat(Matrix4x4.Identity, 4)], Matrix4x4.Identity), []));
    }

    private static Matrix4x4[] Evaluate(AnimationPose pose)
    {
        var locals = new JointPose[4];
        pose.Evaluate(0, locals, new JointPose[4]);
        var result = new Matrix4x4[4];
        for (int i = 0; i < 4; i++)
        {
            result[i] = locals[i].Matrix * (i == 0 ? Matrix4x4.Identity : result[i - 1]);
        }

        return result;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Pole_selects_the_elbow_and_the_wrist_lands_within_a_millimetre(int side)
    {
        var pose = Line();
        var arm = pose.Rig.Limb("a", "b", "c");
        pose.Reach(arm, Vector3.UnitX, new ReachOptions(Pole: side * Vector3.UnitY));
        var joints = Evaluate(pose);
        Assert.True(Vector3.Distance(joints[1].Translation, new Vector3(0.5f, side * MathF.Sqrt(0.75f), 0)) < 0.001f);
        Assert.True(Vector3.Distance(joints[2].Translation, Vector3.UnitX) < 0.001f);
        pose.Reach(arm, 4 * Vector3.UnitY);
        joints = Evaluate(pose);
        Assert.True(Vector3.Distance(joints[1].Translation, Vector3.UnitY) < 0.001f);
        Assert.True(Vector3.Distance(joints[2].Translation, 2 * Vector3.UnitY) < 0.001f);
    }

    [Fact]
    public void Stretch_is_bounded_and_grip_matches_the_socket()
    {
        var pose = Line();
        var arm = pose.Rig.Limb("a", "b", "c");
        pose.Reach(arm, Vector3.UnitX * 3, new ReachOptions(Stretch: 0.25f));
        Assert.Equal(2.5f, Evaluate(pose)[2].Translation.X, 4);
        var socket = Matrix4x4.CreateRotationZ(1) * Matrix4x4.CreateTranslation(1, 1, 0);
        pose.Grip(arm, socket);
        var hand = Evaluate(pose)[2];
        Assert.True(Vector3.Distance(hand.Translation, socket.Translation) < 0.001f);
        Assert.True(Vector3.Distance(Vector3.TransformNormal(Vector3.UnitX, hand), Vector3.TransformNormal(Vector3.UnitX, socket)) < 0.001f);
    }

    [Theory]
    [InlineData(ChainSolver.Fabrik)]
    [InlineData(ChainSolver.Ccd)]
    public void A_chain_reaches_and_can_be_released(ChainSolver solver)
    {
        var pose = Line();
        var chain = new IkChain(pose.Rig, ["a", "b", "c", "d"]);
        var goal = new Vector3(1.3f, 1.4f, -0.3f);
        chain.Reach(pose, goal, solver);
        var result = Evaluate(pose);
        Assert.True(Vector3.Distance(goal, result[3].Translation) < 0.001f, result[3].Translation.ToString());
        goal = 1.5f * Vector3.UnitX;
        chain.Reach(pose, goal, solver);
        Assert.True(Vector3.Distance(goal, Evaluate(pose)[3].Translation) < 0.001f);
        chain.Reach(pose, goal, solver, 0);
        Assert.Equal(3 * Vector3.UnitX, Evaluate(pose)[3].Translation);
    }

    [Theory]
    [InlineData(ChainSolver.Fabrik)]
    [InlineData(ChainSolver.Ccd)]
    public void Limits_bound_the_accumulated_turn_over_twenty_targets(ChainSolver solver)
    {
        var pose = Line();
        float[] limits = [0.1f, 0.5f, 0.7f];
        var chain = new IkChain(pose.Rig, ["a", "b", "c", "d"], limits);
        var random = new Random(40);
        var locals = new JointPose[4];
        for (int trial = 0; trial < 20; trial++)
        {
            chain.Reach(pose, new Vector3(random.NextSingle(), 2, random.NextSingle() - 0.5f), solver);
            pose.Evaluate(0, locals, new JointPose[4]);
            for (int i = 0; i < 3; i++)
            {
                float angle = 2 * MathF.Acos(Math.Min(1, MathF.Abs(locals[i].Rotation.W)));
                Assert.InRange(angle, 0, limits[i] + 0.0001f);
            }

            Assert.True(Evaluate(pose)[3].Translation.Y > 0.1f);
        }
    }

    [Fact]
    public void Tracking_filters_world_points_and_respects_joint_shares()
    {
        var pose = Line();
        var tracker = new GazeTracker(new Gaze(pose.Rig, ["a", "b"], weights: [0, 1]));
        var model = Matrix4x4.CreateTranslation(5, 0, 2);
        var head = model.Translation + Vector3.UnitX;
        tracker.Track(pose, model, head + Vector3.UnitZ, 0);
        tracker.Track(pose, model, head + Vector3.UnitY, MathF.Log(2), smoothing: 1);
        var joints = Evaluate(pose);
        Assert.Equal(Matrix4x4.Identity, joints[0]);
        var forward = Vector3.TransformNormal(Vector3.UnitZ, joints[1]);
        Assert.True(Vector3.Distance(forward, Vector3.Normalize(Vector3.UnitZ + Vector3.UnitY)) < 0.001f);
        tracker.Reset();
        tracker.Track(pose, model, head + Vector3.UnitY, 0);
        Assert.True(Vector3.Distance(Vector3.TransformNormal(Vector3.UnitZ, Evaluate(pose)[1]), Vector3.UnitY) < 0.001f);
    }

    [Fact]
    public void Feet_follow_a_heightfield_and_release_on_zero_weight()
    {
        var pose = Line();
        var limb = pose.Rig.Limb("b", "c", "d");
        var feet = new FootPlacement(pose, "a", new Foot(limb, 0));
        var field = new Heightfield((x, z) => 0.1f * x - 0.6f, 0.01f);
        feet.Update(field, Matrix4x4.Identity, 0);
        var joints = Evaluate(pose);
        Assert.Equal(-0.3f, joints[0].Translation.Y, 4);
        Assert.Equal(-0.3f, joints[3].Translation.Y, 4);
        Assert.True(Vector3.Distance(Vector3.TransformNormal(Vector3.UnitY, joints[3]), field.Normal(3, 0)) < 0.001f);
        feet.Update(field, Matrix4x4.Identity, 0, weight: 0);
        Assert.Equal(0, Evaluate(pose)[0].Translation.Y);
    }
}
