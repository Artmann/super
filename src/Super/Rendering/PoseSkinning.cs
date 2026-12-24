using System.Numerics;
using Rendition;

namespace Super;

/// <summary>The bone matrices of a frame's posed and morphed draws, one range for each draw, kept in buffers reused every frame.</summary>
internal sealed class PoseSkinning(RendererAssets assets)
{
    private static readonly Dictionary<string, float> NoMorphs = [];

    private readonly JointPose[] _pose = new JointPose[Skeleton.MaxJoints];
    private readonly JointPose[] _poseScratch = new JointPose[Skeleton.MaxJoints];
    private Matrix4x4[] _bones = new Matrix4x4[256];
    private float[] _weights = [];
    private int _count;

    /// <summary>The frame's bone matrices so far.</summary>
    public ReadOnlySpan<Matrix4x4> Bones => _bones.AsSpan(0, _count);

    /// <summary>Starts a new frame with no bones.</summary>
    public void Clear() => _count = 0;

    /// <summary>
    /// Works out a draw's bones, from its pose and its morph targets' weights, or none for a draw that stands as it was
    /// made. Once the frame's bones are full, the rest of the models stand in their bind pose rather than fail.
    /// </summary>
    public BoneRange Skin(in ModelDraw draw, ModelOnGpu model, Content content)
    {
        var pose = draw.Pose;
        if (pose is not null)
        {
            CheckPose(pose, model, draw.Model.Index, content);
        }

        var weights = Weights(in draw, model);
        bool morphed = weights.ContainsAnyExcept(0f);
        if (pose is null && !morphed)
        {
            return default;
        }

        // A model with no skeleton follows joint 0, which stays where it is.
        int joints = Math.Max(model.JointCount, 1);
        var range = Take(joints + (morphed ? MorphTargets.WeightMatrices(weights.Length) : 0));
        if (range.Count == 0)
        {
            return default;
        }

        var bones = _bones.AsSpan(range.First, range.Count);
        Stand(pose, draw.PoseAhead, bones[..joints]);
        if (morphed)
        {
            assets.Morph(model.Parts[0].Mesh, bones, weights);
        }

        return range;
    }

    // The skin matrices of a pose, or of a model that has none.
    private void Stand(AnimationPose? pose, float ahead, Span<Matrix4x4> skin)
    {
        if (pose is null)
        {
            skin.Fill(Matrix4x4.Identity);
            return;
        }

        var local = _pose.AsSpan(0, skin.Length);
        pose.Evaluate(ahead, local, _poseScratch.AsSpan(0, skin.Length));
        pose.Rig.Skeleton.SkinMatrices(local, skin);
    }

    // Room for more matrices in the frame's bones, or none when they won't fit.
    private BoneRange Take(int count)
    {
        if (_count + count > Renderer.MaxBones)
        {
            return default;
        }

        if (_count + count > _bones.Length)
        {
            Array.Resize(ref _bones, Math.Min(Math.Max(_bones.Length * 2, _count + count), Renderer.MaxBones));
        }

        _count += count;
        return new BoneRange(_count - count, count);
    }

    // Each morph target's weight: what the pose gives it, or what the draw does in its place.
    private ReadOnlySpan<float> Weights(in ModelDraw draw, ModelOnGpu model)
    {
        int targets = model.Morphs.Length;
        if (_weights.Length < targets)
        {
            _weights = new float[targets];
        }

        var weights = _weights.AsSpan(0, targets);
        weights.Clear();
        if (targets > 0)
        {
            draw.Pose?.Morphs.Evaluate(draw.Pose.Layers, draw.PoseAhead, weights);
        }

        foreach (var (name, weight) in draw.Morphs ?? NoMorphs)
        {
            weights[MorphWeights.Find(model.Morphs, name)] = MorphWeights.Checked(name, weight)!.Value;
        }

        return weights;
    }

    private static void CheckPose(AnimationPose pose, ModelOnGpu model, int index, Content content)
    {
        if (model.JointCount == 0)
        {
            string name = UploadedItems.NameOf(index, content, "a generated mesh");
            throw new InvalidOperationException($"Model {index} ({name}) has no skeleton, so it can't be drawn with a pose.");
        }

        if (pose.Rig.Skeleton.Count != model.JointCount || pose.Rig.Skeleton.Morphs.Length != model.Morphs.Length)
        {
            throw new InvalidOperationException(
                $"The pose's rig has {pose.Rig.Skeleton.Count} joints and {pose.Rig.Skeleton.Morphs.Length} morph targets, but model {index} has {model.JointCount} and {model.Morphs.Length}. Use the rig from the same cooked file.");
        }
    }
}
