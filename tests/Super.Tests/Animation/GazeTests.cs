using System.Numerics;
using Rendition;

namespace Super.Tests.Animation;

public class GazeTests
{
    private const float Close = 1e-4f;

    // A body with a chest one unit up and a head half a unit above that, under a root that turns the model a quarter
    // round y and doubles it, so the model's space isn't the skeleton's. At rest the head looks the way the model
    // faces, +z.
    private static readonly Matrix4x4 Root = Matrix4x4.CreateScale(2f) * Matrix4x4.CreateRotationY(MathF.PI / 2f);

    private static Rig Body()
    {
        JointPose[] rest =
        [
            JointPose.Identity,
            new(new Vector3(0f, 1f, 0f), Quaternion.Identity, Vector3.One),
            new(new Vector3(0f, 0.5f, 0f), Quaternion.Identity, Vector3.One),
        ];
        var skeleton = new Skeleton(["body", "chest", "head"], [-1, 0, 1], rest, [.. Enumerable.Repeat(Matrix4x4.Identity, 3)], Root);
        return new Rig(skeleton, []);
    }

    [Fact]
    public void At_rest_the_head_looks_the_way_the_model_faces()
    {
        var rig = Body();
        var look = new Gaze(rig, ["head"]);

        Assert.True(Vector3.Distance(Vector3.UnitZ, Facing(new AnimationPose(rig), look)) < Close);
    }

    [Fact]
    public void The_head_turns_to_face_a_target_off_to_the_side()
    {
        var rig = Body();
        var pose = new AnimationPose(rig);
        var look = new Gaze(rig, ["head"]);
        var head = Model(pose)[2].Translation;

        pose.Look(look, head + new Vector3(5f, 0f, 0f));

        Assert.True(Vector3.Distance(Vector3.UnitX, Facing(pose, look)) < Close, $"the head faces {Facing(pose, look)}");
    }

    [Fact]
    public void A_head_given_its_own_forward_looks_along_it()
    {
        var rig = Body();
        var pose = new AnimationPose(rig);

        // The root turns the head's own +x to the model's -z.
        var look = new Gaze(rig, ["head"], forward: Vector3.UnitX);
        var atRest = Facing(pose, look);
        pose.Look(look, Model(pose)[2].Translation + new Vector3(5f, 0f, 0f));

        Assert.True(Vector3.Distance(-Vector3.UnitZ, atRest) < Close, $"at rest the head faces {atRest}");
        Assert.True(Vector3.Distance(Vector3.UnitX, Facing(pose, look)) < Close, $"the head faces {Facing(pose, look)}");
    }

    [Fact]
    public void A_chain_shares_the_turn_evenly()
    {
        var rig = Body();
        var pose = new AnimationPose(rig);
        var look = new Gaze(rig, ["chest", "head"]);
        var before = Model(pose);

        pose.Look(look, before[2].Translation + new Vector3(5f, 0f, 0f));
        var after = Model(pose);

        // A quarter turn to the target, an eighth in the chest and an eighth more in the head.
        Assert.True(Vector3.Distance(Vector3.UnitX, Facing(pose, look)) < Close);
        Assert.Equal(MathF.PI / 4f, AngleBetween(Turn(before[1]), Turn(after[1])), 4);
        Assert.Equal(MathF.PI / 4f, AngleBetween(Turn(after[1]), Turn(after[2])), 4);
    }

    [Fact]
    public void The_turn_stops_at_the_largest_angle()
    {
        var rig = Body();
        var pose = new AnimationPose(rig);
        var look = new Gaze(rig, ["chest", "head"]);

        pose.Look(look, Model(pose)[2].Translation + new Vector3(5f, 0f, 0f), maxAngle: MathF.PI / 6f);

        // Thirty degrees from +z towards +x.
        Assert.True(Vector3.Distance(new Vector3(0.5f, 0f, MathF.Sqrt(3f) / 2f), Facing(pose, look)) < Close, $"the head faces {Facing(pose, look)}");
    }

    [Fact]
    public void Half_the_weight_turns_half_way_and_none_takes_the_look_away()
    {
        var rig = Body();
        var pose = new AnimationPose(rig);
        var look = new Gaze(rig, ["head"]);
        var target = Model(pose)[2].Translation + new Vector3(5f, 0f, 0f);

        pose.Look(look, target, weight: 0.5f);
        var half = Facing(pose, look);
        pose.Look(look, target, weight: 0f);

        Assert.True(Vector3.Distance(Vector3.Normalize(new Vector3(1f, 0f, 1f)), half) < Close, $"half way faces {half}");
        Assert.True(Vector3.Distance(Vector3.UnitZ, Facing(pose, look)) < Close);
    }

    [Fact]
    public void A_target_above_tips_the_head_up()
    {
        var rig = Body();
        var pose = new AnimationPose(rig);
        var look = new Gaze(rig, ["head"]);

        pose.Look(look, Model(pose)[2].Translation + new Vector3(0f, 3f, 3f));

        Assert.True(Vector3.Distance(Vector3.Normalize(new Vector3(0f, 1f, 1f)), Facing(pose, look)) < Close, $"the head faces {Facing(pose, look)}");
    }

    [Fact]
    public void Looking_allocates_nothing_once_warm()
    {
        var rig = Body();
        var pose = new AnimationPose(rig);
        var look = new Gaze(rig, ["chest", "head"]);
        var locals = new JointPose[3];
        var scratch = new JointPose[3];
        pose.Look(look, new Vector3(4f, 3f, 1f));
        pose.Evaluate(0f, locals, scratch);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            pose.Look(look, new Vector3(4f, 3f, i));
            pose.Evaluate(0f, locals, scratch);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void A_chain_whose_joints_are_not_each_under_the_one_before_throws()
    {
        var error = Assert.Throws<ArgumentException>(() => new Gaze(Body(), ["head", "chest"]));

        Assert.Equal("A gaze's joints must each be under the one before, but chest isn't under head. (Parameter 'joints')", error.Message);
    }

    [Fact]
    public void A_gaze_for_another_rig_throws()
    {
        var gaze = new Gaze(Body(), ["head"]);

        var error = Assert.Throws<ArgumentException>(() => new AnimationPose(Body()).Look(gaze, Vector3.Zero));

        Assert.Equal("The gaze is for another rig. (Parameter 'gaze')", error.Message);
    }

    // Where the look's last joint looks in the model.
    private static Vector3 Facing(AnimationPose pose, Gaze look) =>
        Vector3.Normalize(Vector3.Transform(look.Forward, Turn(Model(pose)[look.Rig.Skeleton.IndexOf("head")])));

    private static Matrix4x4[] Model(AnimationPose pose)
    {
        var skeleton = pose.Rig.Skeleton;
        var locals = new JointPose[skeleton.Count];
        pose.Evaluate(0f, locals, new JointPose[skeleton.Count]);
        var globals = new Matrix4x4[skeleton.Count];
        for (int i = 0; i < globals.Length; i++)
        {
            globals[i] = skeleton.Parents[i] >= 0 ? locals[i].Matrix * globals[skeleton.Parents[i]] : locals[i].Matrix;
        }

        return [.. globals.Select(global => global * skeleton.RootTransform)];
    }

    private static Quaternion Turn(Matrix4x4 joint)
    {
        Matrix4x4.Decompose(joint, out _, out var turn, out _);
        return turn;
    }

    private static float AngleBetween(Quaternion a, Quaternion b) =>
        2f * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(a, b)), 0f, 1f));
}
