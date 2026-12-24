using System.Numerics;
using Rendition;

namespace Super.Tests.Animation;

public sealed class MorphWeightTests
{
    private const float Tolerance = 0.0001f;
    private const float None = float.NaN;

    /// <summary>A rig with a smile and a blink. Clip 0 blinks and has no smile, clip 1 smiles over two seconds, and clip 2 moves neither.</summary>
    private static AnimationPose Pose()
    {
        var rig = new Rig(TestRig.Skeleton().WithMorphs(["smile", "blink"]),
        [
            TestRig.Idle().WithMorphWeights([None, 0f, None, 1f]),
            TestRig.Move().WithMorphWeights([0f, None, 0.4f, None, 1f, None]),
            TestRig.Wave(),
        ]);
        return new AnimationPose(rig);
    }

    private static float[] Weights(AnimationPose pose, float ahead = 0f)
    {
        var weights = new float[2];
        pose.Morphs.Evaluate(pose.Layers, ahead, weights);
        return weights;
    }

    private static PoseLayer Layer(int clip, float time, float amount = 1f, BoneMask? mask = null) => new(clip, time, 1f, amount, Loops: false, mask);

    [Fact]
    public void A_clips_weights_run_between_its_frames_and_on_past_the_tick()
    {
        var pose = Pose();
        pose.Add(Layer(1, time: 0.5f));

        // Half way from 0 to 0.4, and a second later half way from 0.4 to 1.
        Assert.Equal(0.2f, Weights(pose)[0], Tolerance);
        Assert.Equal(0.7f, Weights(pose, ahead: 1f)[0], Tolerance);
        Assert.Equal(0f, Weights(pose)[1]);
    }

    [Fact]
    public void A_layer_moves_the_weights_as_far_as_its_amount_and_relaxes_what_its_clip_doesnt_move()
    {
        var pose = Pose();
        pose.Add(Layer(0, time: 1f));
        pose.Add(Layer(1, time: 1f, amount: 0.25f));

        Assert.Equal(0.1f, Weights(pose)[0], Tolerance);
        Assert.Equal(0.75f, Weights(pose)[1], Tolerance);
    }

    [Fact]
    public void A_masked_layer_leaves_alone_what_its_clip_doesnt_move()
    {
        var pose = Pose();
        var arm = pose.Rig.Mask(TestRig.Child);
        pose.Add(Layer(0, time: 1f));
        pose.Add(Layer(1, time: 1f, amount: 0.5f, arm));
        pose.Add(Layer(2, time: 1f, amount: 1f, arm));

        Assert.Equal(0.2f, Weights(pose)[0], Tolerance);
        Assert.Equal(1f, Weights(pose)[1], Tolerance);
    }

    [Fact]
    public void A_weight_the_game_sets_wins_over_the_clips_until_its_handed_back()
    {
        var pose = Pose();
        pose.Add(Layer(1, time: 2f));

        pose.Morph("smile", 0.3f);
        Assert.Equal([0.3f, 0f], Weights(pose));

        pose.Morph("smile", null);
        Assert.Equal([1f, 0f], Weights(pose));
    }

    [Fact]
    public void An_unknown_target_or_a_weight_that_isnt_a_number_is_refused()
    {
        var pose = Pose();

        Assert.Contains("The model has no morph target called wink. It has: smile, blink.", Assert.Throws<ArgumentException>(() => pose.Morph("wink", 1f)).Message);
        Assert.Contains("The weight of morph target smile must be a number.", Assert.Throws<ArgumentOutOfRangeException>(() => pose.Morph("smile", float.NaN)).Message);
        var plain = new AnimationPose(TestRig.Rig());
        Assert.Contains("The model has no morph targets, so it has none called smile.", Assert.Throws<ArgumentException>(() => plain.Morph("smile", 1f)).Message);
    }

    [Fact]
    public void A_clip_needs_whole_frames_of_weights()
    {
        var problem = Assert.Throws<ArgumentException>(() => TestRig.Move().WithMorphWeights([0f, 1f]));

        Assert.Contains("Clip move has 3 frames, so it can't have 2 morph weights.", problem.Message);
    }

    [Fact]
    public void A_static_model_cant_have_morphs()
    {
        var options = new ModelOptions { Static = true, Morphs = new Dictionary<string, float> { ["smile"] = 1f } };

        var problem = Assert.Throws<ArgumentException>(() => options.Check(7, posed: false, "options"));

        Assert.Contains("Model 7 is static, so it can't change shape with morphs.", problem.Message);
    }
}
