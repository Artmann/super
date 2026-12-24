using System.Numerics;
using Rendition;

namespace Super.Tests.Animation;

public sealed class ModifierTests
{
    private static AnimationPose Make()
    {
        var skeleton = new Skeleton(["hip", "tip"], [-1, 0],
            [JointPose.Identity, JointPose.Identity with { Position = Vector3.UnitX }],
            [Matrix4x4.Identity, Matrix4x4.Identity], Matrix4x4.CreateScale(2));
        return new AnimationPose(new Rig(skeleton, []));
    }

    private sealed class Shift : IPoseModifier
    {
        public Vector3 Result;
        public int Calls;

        public void Apply(ref PoseContext pose, GameTime time)
        {
            Calls++;
            var tip = pose.Model(1);
            pose.SetModel(1, tip);
            var root = pose.Local(0);
            root.Position += Vector3.UnitY;
            pose.SetLocal(0, root);
            Result = pose.Model(1).Translation;
        }
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void Parent_moves_cached_child_and_weights_compose_in_order(float weight)
    {
        var pose = Make();
        var first = new Shift();
        var last = new Shift();
        var slot = pose.Modifiers.Add(first);
        slot.Weight = weight;
        pose.Modifiers.Add(last);
        pose.UpdateModifiers(new GameTime(60));
        Span<JointPose> result = stackalloc JointPose[2];
        pose.Evaluate(0, result, stackalloc JointPose[2]);
        Assert.Equal(Vector3.UnitX, result[1].Position);
        Assert.Equal(1 + weight, result[0].Position.Y);
        Assert.Equal(new Vector3(2, 2 * (1 + weight), 0), last.Result);
        pose.Evaluate(0.01f, result, stackalloc JointPose[2]);
        Assert.Equal(weight == 0 ? 0 : 1, first.Calls);
        Assert.Equal(1, last.Calls);
        slot.Enabled = false;
        pose.UpdateModifiers(new GameTime(60));
        Assert.Equal(2, last.Result.Y);
    }

    [Fact]
    public void Ticking_and_sampling_are_allocation_free()
    {
        var pose = Make();
        var time = new GameTime(60);
        pose.Modifiers.Add(new Shift()).Weight = 0.5f;
        var result = new JointPose[2];
        var scratch = new JointPose[2];
        pose.UpdateModifiers(time);
        pose.Evaluate(0, result, scratch);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            pose.UpdateModifiers(time);
            pose.Evaluate(0, result, scratch);
        }

        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    [Fact]
    public void Hinge_rejects_swing_and_clamps_twist()
    {
        var hinge = new JointLimit(0, Vector3.UnitX, 0, -0.5f, 0.5f);
        var input = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 1);
        var result = hinge.Clamp(Quaternion.Identity, input);
        Assert.Equal(MathF.Sin(0.25f), result.X, 5);
        Assert.Equal(0, result.Y, 5);
    }
}
