using System.Numerics;
using Rendition;
using Super.Cook.Models;

namespace Super.Cook.Tests;

public class RetargetTests
{
    private const float Tolerance = 1e-4f;

    /// <summary>A skeleton's joint names, their parents, parents first, and their rest poses.</summary>
    private sealed record TestBody(string[] Names, int[] Parents, JointPose[] Rest);

    private static readonly string[] Mixamo =
    [
        "mixamorig:Hips", "mixamorig:Spine", "mixamorig:Spine1", "mixamorig:Neck", "mixamorig:Head",
        "mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:LeftHand",
        "mixamorig:RightArm", "mixamorig:RightForeArm", "mixamorig:RightHand",
        "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot",
        "mixamorig:RightUpLeg", "mixamorig:RightLeg", "mixamorig:RightFoot",
    ];

    private static readonly string[] Unreal =
    [
        "pelvis", "spine_01", "spine_02", "neck_01", "head",
        "upperarm_l", "lowerarm_l", "hand_l",
        "upperarm_r", "lowerarm_r", "hand_r",
        "thigh_l", "calf_l", "foot_l",
        "thigh_r", "calf_r", "foot_r",
    ];

    private const int Hips = 0;
    private const int Spine = 1;
    private const int LeftUpperArm = 5;
    private const int LeftLowerArm = 6;
    private const int RightUpperArm = 8;
    private const int RightLowerArm = 9;
    private const int LeftUpperLeg = 11;
    private const int LeftLowerLeg = 12;
    private const int LeftFoot = 13;
    private const int RightFoot = 16;

    private static readonly int[] Parents = [-1, 0, 1, 2, 3, 2, 5, 6, 2, 8, 9, 0, 11, 12, 0, 14, 15];

    /// <summary>
    /// A body whose hips stand <paramref name="scale"/> up, 0.95 of it above the ankles, facing +z with its left along
    /// +x, turned by <paramref name="facing"/>. Its arms are held out level, or lowered by <paramref name="armsDown"/>.
    /// </summary>
    private static TestBody Body(string[] names, float scale = 1f, float armsDown = 0f, Quaternion? facing = null)
    {
        JointPose At(float x, float y, Quaternion? turn = null) => new(new Vector3(x, y, 0f) * scale, turn ?? Quaternion.Identity, Vector3.One);
        var rest = new[]
        {
            At(0f, 1f, facing), At(0f, 0.1f), At(0f, 0.2f), At(0f, 0.2f), At(0f, 0.1f),
            At(0.2f, 0.15f, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -armsDown)), At(0.3f, 0f), At(0.25f, 0f),
            At(-0.2f, 0.15f, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, armsDown)), At(-0.3f, 0f), At(-0.25f, 0f),
            At(0.1f, -0.05f), At(0f, -0.45f), At(0f, -0.45f),
            At(-0.1f, -0.05f), At(0f, -0.45f), At(0f, -0.45f),
        };
        return new TestBody(names, Parents, rest);
    }

    private static RetargetSkeleton Skeleton(TestBody body) =>
        new(body.Parents, body.Rest, HumanoidBones.Find(body.Names, body.Parents));

    /// <summary>The rest pose, frame after frame, each frame changed by one of <paramref name="poses"/>.</summary>
    private static JointPose[] Frames(JointPose[] rest, params Action<JointPose[]>[] poses)
    {
        var frames = new JointPose[poses.Length * rest.Length];
        for (int frame = 0; frame < poses.Length; frame++)
        {
            var pose = (JointPose[])rest.Clone();
            poses[frame](pose);
            pose.CopyTo(frames, frame * rest.Length);
        }

        return frames;
    }

    private static Matrix4x4[] Globals(int[] parents, ReadOnlySpan<JointPose> locals)
    {
        var globals = new Matrix4x4[parents.Length];
        for (int joint = 0; joint < parents.Length; joint++)
        {
            globals[joint] = parents[joint] >= 0 ? locals[joint].Matrix * globals[parents[joint]] : locals[joint].Matrix;
        }

        return globals;
    }

    private static Vector3 Direction(Matrix4x4[] globals, int from, int to) => Vector3.Normalize(globals[to].Translation - globals[from].Translation);

    private static void Near(Vector3 expected, Vector3 actual)
    {
        Assert.True(Vector3.Distance(expected, actual) < Tolerance, $"Expected {expected}, got {actual}.");
    }

    [Fact]
    public void Leaves_a_clip_unchanged_on_its_own_skeleton()
    {
        var body = Body(Mixamo);
        var skeleton = Skeleton(body);
        var source = Frames(body.Rest, pose =>
        {
            pose[Hips].Position += new Vector3(0.3f, -0.1f, 0.2f);
            pose[Hips].Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.4f);
            pose[Spine].Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.2f);
            pose[LeftUpperArm].Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f);
            pose[RightLowerArm].Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -0.7f);
        });

        var frames = new ClipRetarget(skeleton, skeleton).Frames(source);

        Assert.Equal(source.Length, frames.Length);
        for (int joint = 0; joint < frames.Length; joint++)
        {
            Near(source[joint].Position, frames[joint].Position);
            Assert.True(MathF.Abs(Quaternion.Dot(source[joint].Rotation, frames[joint].Rotation)) > 0.99999f, $"Joint {joint} turned {frames[joint].Rotation}, not {source[joint].Rotation}.");
        }
    }

    [Theory]
    // A body twice as tall moves its hips twice as far.
    [InlineData(1f, 2f, 0.5f, 1f)]
    // Mixamo's centimetres onto a body in metres.
    [InlineData(100f, 1f, 50f, 0.5f)]
    public void Moves_the_hips_as_far_as_the_source_times_how_much_taller_the_target_is(float sourceScale, float targetScale, float forward, float expected)
    {
        var from = Body(Mixamo, sourceScale);
        var to = Body(Unreal, targetScale);
        var source = Frames(from.Rest, pose => pose[Hips].Position += new Vector3(0f, 0f, forward));

        var frames = new ClipRetarget(Skeleton(from), Skeleton(to)).Frames(source);

        Near(new Vector3(0f, targetScale, expected), frames[Hips].Position);
    }

    [Fact]
    public void Walks_level_from_a_skeleton_that_leans_at_rest()
    {
        var from = Body(Mixamo);
        // The spine leans 0.1 forward for each 0.1 up, so the head is ahead of the hips.
        from.Rest[Spine].Position = new Vector3(0f, 0.1f, 0.1f);
        var source = Frames(from.Rest, pose => pose[Hips].Position += new Vector3(0f, 0f, 2f));

        var frames = new ClipRetarget(Skeleton(from), Skeleton(Body(Unreal))).Frames(source);

        Near(new Vector3(0f, 1f, 2f), frames[Hips].Position);
    }

    [Fact]
    public void Lays_an_arm_held_down_at_rest_along_one_held_out()
    {
        var from = Body(Unreal);
        var to = Body(Mixamo, armsDown: MathF.PI / 4f);
        var raise = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f);
        var source = Frames(from.Rest, _ => { }, pose => pose[LeftUpperArm].Rotation = raise);

        var frames = new ClipRetarget(Skeleton(from), Skeleton(to)).Frames(source);

        var rest = Globals(to.Parents, frames.AsSpan(0, to.Rest.Length));
        Near(Vector3.UnitX, Direction(rest, LeftUpperArm, LeftLowerArm));
        Near(-Vector3.UnitX, Direction(rest, RightUpperArm, RightLowerArm));
        var raised = Globals(to.Parents, frames.AsSpan(to.Rest.Length, to.Rest.Length));
        Near(Vector3.UnitY, Direction(raised, LeftUpperArm, LeftLowerArm));
        Near(-Vector3.UnitX, Direction(raised, RightUpperArm, RightLowerArm));
    }

    [Fact]
    public void Turns_and_moves_a_body_that_faces_another_way_along_its_own_front()
    {
        // Turned a quarter about y, the body's left is -z, so its front is +x.
        var from = Body(Mixamo);
        var to = Body(Unreal, facing: Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f));
        var raise = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f);
        var source = Frames(from.Rest, _ => { }, pose =>
        {
            pose[Hips].Position += new Vector3(0f, 0f, 0.5f);
            pose[LeftUpperArm].Rotation = raise;
        });

        var frames = new ClipRetarget(Skeleton(from), Skeleton(to)).Frames(source);

        var rest = Globals(to.Parents, frames.AsSpan(0, to.Rest.Length));
        Near(-Vector3.UnitZ, Direction(rest, LeftUpperArm, LeftLowerArm));
        var moved = Globals(to.Parents, frames.AsSpan(to.Rest.Length, to.Rest.Length));
        Near(new Vector3(0.5f, 1f, 0f), moved[Hips].Translation);
        Near(Vector3.UnitY, Direction(moved, LeftUpperArm, LeftLowerArm));
    }

    /// <summary>A body as tall as <see cref="Body"/>'s, with thighs of 0.6 and shins of 0.3 where its are both 0.45.</summary>
    private static TestBody LongThighs()
    {
        var body = Body(Unreal);
        foreach (int hip in new[] { LeftUpperLeg, LeftUpperLeg + 3 })
        {
            body.Rest[hip + 1].Position = new Vector3(0f, -0.6f, 0f);
            body.Rest[hip + 2].Position = new Vector3(0f, -0.3f, 0f);
        }

        return body;
    }

    /// <summary>
    /// Squats with both feet where they rest: the thighs turned 60 degrees forward, the shins back under them and the
    /// feet level, so each leg is half as long, 0.45, and the hips are 0.45 lower.
    /// </summary>
    private static void Squat(JointPose[] pose)
    {
        pose[Hips].Position -= new Vector3(0f, 0.45f, 0f);
        foreach (int hip in new[] { LeftUpperLeg, LeftUpperLeg + 3 })
        {
            pose[hip].Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 3f);
            pose[hip + 1].Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 2f * MathF.PI / 3f);
            pose[hip + 2].Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 3f);
        }
    }

    [Fact]
    public void Plants_the_feet_where_the_sources_are_on_legs_of_other_proportions()
    {
        var from = Body(Mixamo);
        var to = LongThighs();
        var source = Frames(from.Rest, Squat);

        var free = Globals(to.Parents, new ClipRetarget(Skeleton(from), Skeleton(to)).Frames(source));
        var planted = Globals(to.Parents, new ClipRetarget(Skeleton(from), Skeleton(to), plantFeet: true).Frames(source));

        // Unplanted, the thigh carries the foot 0.6 sin 60 forward and the shin only 0.3 sin 60 back.
        Near(new Vector3(0.1f, 0.05f, 0.25981f), free[LeftFoot].Translation);
        Near(new Vector3(0.1f, 0.05f, 0f), planted[LeftFoot].Translation);
        Near(new Vector3(-0.1f, 0.05f, 0f), planted[RightFoot].Translation);
        Near(Vector3.UnitZ, Vector3.TransformNormal(Vector3.UnitZ, planted[LeftFoot]));
        Assert.True(planted[LeftLowerLeg].Translation.Z > 0.1f, $"The knee is at {planted[LeftLowerLeg].Translation}, not in front.");
    }

    [Fact]
    public void Leaves_a_foot_lifted_off_the_ground_where_the_turned_leg_puts_it()
    {
        var from = Body(Mixamo);
        var to = LongThighs();
        // The same squat without lowering the hips: both feet are 0.45 up, almost half the hips' height.
        var source = Frames(from.Rest, pose =>
        {
            Squat(pose);
            pose[Hips].Position = from.Rest[Hips].Position;
        });

        var free = new ClipRetarget(Skeleton(from), Skeleton(to)).Frames(source);
        var planted = new ClipRetarget(Skeleton(from), Skeleton(to), plantFeet: true).Frames(source);

        Near(new Vector3(0.1f, 0.5f, 0.25981f), Globals(to.Parents, free)[LeftFoot].Translation);
        Near(new Vector3(0.1f, 0.5f, 0.25981f), Globals(to.Parents, planted)[LeftFoot].Translation);
    }

    [Fact]
    public void Leaves_joints_that_are_no_human_bone_at_rest()
    {
        var from = Body(Mixamo);
        var body = Body(Unreal);
        var ponytail = new JointPose(new Vector3(0f, 0.1f, -0.1f), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.3f), Vector3.One);
        var to = new TestBody([.. body.Names, "ponytail"], [.. body.Parents, 4], [.. body.Rest, ponytail]);
        var source = Frames(from.Rest, pose => pose[Spine].Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.5f));

        var frames = new ClipRetarget(Skeleton(from), Skeleton(to)).Frames(source);

        Assert.Equal(ponytail, frames[^1]);
    }

    [Fact]
    public void Refuses_a_skeleton_that_isnt_a_humanoid()
    {
        var body = Body(Mixamo);
        string[] names = [.. body.Names[..11], "a", "b", "c", "d", "e", "f"];

        var error = Assert.Throws<ArgumentException>(() => Skeleton(body with { Names = names }));

        Assert.StartsWith("The skeleton isn't a humanoid; it has no LeftUpperLeg, LeftLowerLeg, LeftFoot, RightUpperLeg, RightLowerLeg, RightFoot.", error.Message);
    }
}
