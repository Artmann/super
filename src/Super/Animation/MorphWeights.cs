using Rendition;

namespace Super;

/// <summary>
/// The weights of a pose's morph targets, such as a face's smile: what its layers' clips give, with the ones the game set
/// in their place.
/// </summary>
internal sealed class MorphWeights(Rig rig)
{
    private readonly float?[] _set = new float?[rig.Skeleton.Morphs.Length];
    private readonly float[] _scratch = new float[rig.Skeleton.Morphs.Length];

    /// <summary>Holds a target at a weight whatever the clips say, or with null hands it back to them.</summary>
    public void Set(string name, float? weight) => _set[Find(rig.Skeleton.Morphs, name)] = Checked(name, weight);

    /// <summary>
    /// Works out every target's weight <paramref name="ahead"/> seconds after the last tick. Each layer moves the
    /// weights so far towards its clip's by its amount, as it does the joints. A target the clip has no curve for goes
    /// towards 0, so a face relaxes as a talking clip fades out, but under a mask it's left alone, since a wave of an arm
    /// says nothing about the face.
    /// </summary>
    public void Evaluate(ReadOnlySpan<PoseLayer> layers, float ahead, Span<float> weights)
    {
        weights.Clear();
        foreach (ref readonly var layer in layers)
        {
            var clip = rig.Clips[layer.Clip];
            clip.SampleMorphs(layer.ClipTime(clip, ahead), _scratch);
            for (int i = 0; i < weights.Length; i++)
            {
                if (!float.IsNaN(_scratch[i]))
                {
                    weights[i] = float.Lerp(weights[i], _scratch[i], layer.Amount);
                }
                else if (layer.Mask is null)
                {
                    weights[i] *= 1f - layer.Amount;
                }
            }
        }

        for (int i = 0; i < weights.Length; i++)
        {
            weights[i] = _set[i] ?? weights[i];
        }
    }

    /// <summary>The number of the target with this name. Throws for one the model hasn't got, naming those it has.</summary>
    public static int Find(string[] names, string name)
    {
        int index = Array.IndexOf(names, name);
        return index >= 0 ? index : throw new ArgumentException(names.Length == 0
            ? $"The model has no morph targets, so it has none called {name}."
            : $"The model has no morph target called {name}. It has: {string.Join(", ", names)}.", nameof(name));
    }

    /// <summary>The weight, or an exception for one that isn't a number.</summary>
    public static float? Checked(string name, float? weight) => weight is null || float.IsFinite(weight.Value)
        ? weight
        : throw new ArgumentOutOfRangeException(nameof(weight), weight, $"The weight of morph target {name} must be a number.");
}

/// <summary>Setting a character's morph targets from the game.</summary>
public static class PoseMorphs
{
    /// <summary>
    /// Holds one of the model's morph targets, such as a face's smile, at a weight: 0 for none of it and 1 for all of
    /// it. It takes the place of what the clips give that target, until it's set again or handed back to them with null.
    /// </summary>
    public static void Morph(this Animator animator, string name, float? weight) => animator.Pose.Morph(name, weight);

    /// <inheritdoc cref="Morph(Animator, string, float?)"/>
    public static void Morph(this AnimationPose pose, string name, float? weight) => pose.Morphs.Set(name, weight);
}
