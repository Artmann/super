using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// One clip's part in a pose. Layers apply in order: each moves the pose so far towards
/// its clip by <see cref="Amount"/>, scaled per joint by the mask, if there is one.
/// Time is at the last tick; the display adds how far it is into the next tick times
/// <see cref="Speed"/>, and wraps it when the layer loops.
/// </summary>
public readonly record struct PoseLayer(int Clip, float Time, float Speed, float Amount, bool Loops, BoneMask? Mask)
{
    /// <summary>The moment of <paramref name="clip"/>, this layer's, that shows <paramref name="ahead"/> seconds after the last tick.</summary>
    internal float ClipTime(AnimationClip clip, float ahead)
    {
        float time = Time + ahead * Speed;
        return Loops && clip.Duration > 0f ? ((time % clip.Duration) + clip.Duration) % clip.Duration : time;
    }
}

/// <summary>
/// Which clips a model is playing, at what time and how strongly. An <see cref="Animator"/>
/// keeps one up to date; a view hands it to the renderer, which samples the clips and
/// skins the model. Its layers hold no joint data, so a headless game can look at it.
/// A game can also set and turn joints itself through <see cref="Joints"/>, which go over
/// whatever the layers give, such as a body knocked back by a blow, and reach limbs to goals
/// by IK, such as a hand bringing a sword onto what it strikes.
/// </summary>
public sealed class AnimationPose
{
    private readonly HeldJoints _held = new();
    private PoseLayer[] _layers = new PoseLayer[6];
    private AnimatorJoints? _places;

    public AnimationPose(Rig rig)
    {
        Rig = rig;
        Joints = new PoseJoints(rig.Skeleton);
        Morphs = new MorphWeights(rig);
    }

    public Rig Rig { get; }

    public int LayerCount { get; private set; }

    public ReadOnlySpan<PoseLayer> Layers => _layers.AsSpan(0, LayerCount);

    /// <summary>
    /// The joints the game sets, turns, looks with and reaches over the layers. They stay until
    /// <see cref="PoseJoints.Clear"/>; taking the layers away leaves them.
    /// </summary>
    public PoseJoints Joints { get; }

    /// <summary>The weights of the model's morph targets, from the layers and from <see cref="PoseMorphs.Morph(AnimationPose, string, float?)"/>.</summary>
    internal MorphWeights Morphs { get; }

    /// <summary>
    /// Where the model was last drawn with this pose, in the world, so its clips' sounds play
    /// where it stands. Null until it's drawn.
    /// </summary>
    internal Matrix4x4? Drawn { get; set; }

    /// <summary>
    /// Changes whenever the game sets, turns or reaches a joint, or physics takes or lets go of
    /// joints, so whoever works the joints out knows to again.
    /// </summary>
    internal int Version => _held.Version + Joints.Version;

    /// <summary>
    /// Whether physics holds any joints, such as while a ragdoll is simulated or blending back to the clips.
    /// </summary>
    public bool IsPhysical => _held.IsActive;

    /// <summary>Takes away the layers. Joints set by the game stay until <see cref="PoseJoints.Clear"/>.</summary>
    public void Clear()
    {
        LayerCount = 0;
        _places?.Invalidate();
    }

    /// <summary>
    /// Where this pose puts the joints in the model, for a <see cref="Posed"/> entity, which has no animator to keep them.
    /// They're worked out again whenever the layers or the joints change.
    /// </summary>
    internal AnimatorJoints Places => _places ??= new AnimatorJoints(Rig.Skeleton, this);

    /// <summary>
    /// Bends a limb so the point its tip holds reaches a goal in the model's space, by
    /// turning its upper and lower joints. The bend stays on the side the layers give, so an
    /// elbow never folds backwards, and the end keeps the way the layers turned it, so a hand
    /// brings its sword over without twisting it. The point is in the tip's own space, such
    /// as how far along a blade; leave it out for the tip itself. A goal out of reach
    /// stretches the limb towards it. The weight mixes from the layers' pose, at 0, to the
    /// goal, at 1; a weight of 0 takes the reach away. It stays until it's reached again or
    /// the joints are cleared, and like a set joint isn't moved ahead between ticks, but the
    /// layers under it are, so set it in Draw for a limb that follows the clip smoothly.
    /// </summary>
    public void Reach(Limb limb, Vector3 goal, float weight = 1f, Vector3 point = default) =>
        Reach(limb, goal, default(ReachOptions), weight, point);

    /// <summary>Reaches with a model-space pole, optional end orientation and bounded extra length.</summary>
    public void Reach(Limb limb, Vector3 goal, ReachOptions options, float weight = 1f, Vector3 point = default)
    {
        options.Check();
        if (limb.Rig != Rig)
        {
            throw new ArgumentException("The limb is for another rig.", nameof(limb));
        }

        if (!float.IsFinite(goal.LengthSquared() + point.LengthSquared()))
        {
            throw new ArgumentException($"A reach needs a goal and point that are numbers, not {goal} and {point}.", nameof(goal));
        }

        if (!(weight >= 0 && weight <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(weight));
        }
        Joints.Ik.Reach(limb.Joints, goal, weight, point, options);
    }

    /// <summary>
    /// Turns a chain of joints, such as the chest, neck and head, named by a <see cref="Gaze"/> for this pose's
    /// rig, so its last joint looks at a target in the model's space. The turn is shared evenly along the chain, and
    /// goes no further than <paramref name="maxAngle"/>, in
    /// radians, from where the layers had the last joint looking. The weight mixes from the layers' pose, at 0, to
    /// the whole turn, at 1; a weight of 0 takes the look away. It comes after set joints and turns and before
    /// reaches, so a hand still reaches its goal from a turned chest. It stays until it's looked again or the joints
    /// are cleared, and isn't moved ahead between ticks, so move the target smoothly, as a head would.
    /// </summary>
    public void Look(Gaze gaze, Vector3 target, float weight = 1f, float maxAngle = MathF.PI)
    {
        if (gaze.Rig != Rig)
        {
            throw new ArgumentException("The gaze is for another rig.", nameof(gaze));
        }

        if (!float.IsFinite(target.X + target.Y + target.Z))
        {
            throw new ArgumentException($"A look needs a target that is a number, not {target}.", nameof(target));
        }

        if (!(weight >= 0f && weight <= 1f))
        {
            throw new ArgumentOutOfRangeException(nameof(weight), weight, "A look's weight runs from 0 to 1.");
        }

        if (!(maxAngle >= 0f && maxAngle <= MathF.PI))
        {
            throw new ArgumentOutOfRangeException(nameof(maxAngle), maxAngle, "A look's largest turn runs from 0 to pi radians.");
        }

        Joints.Ik.Look(gaze.Joints, target, weight, maxAngle);
    }

    /// <summary>Adds a layer. Layers with no amount are left out, since they'd change nothing.</summary>
    public void Add(in PoseLayer layer)
    {
        if (layer.Amount <= 0f)
        {
            return;
        }

        Rig.ClipIndex.Check(new ClipRef(layer.Clip));
        if (layer.Mask is { } mask && mask.Rig != Rig)
        {
            throw new ArgumentException("The mask is for another rig.", nameof(layer));
        }

        if (LayerCount == _layers.Length)
        {
            Array.Resize(ref _layers, _layers.Length * 2);
        }

        _layers[LayerCount++] = layer;
        _places?.Invalidate();
    }

    /// <summary>
    /// Works out the joints' local poses at a moment: <paramref name="ahead"/> seconds
    /// after the last tick, for a display between ticks. The result starts from the
    /// skeleton's rest pose, so a pose with no layers is the model as modelled. Set joints
    /// go over the layers, then turns go on, then limbs reach, then the joints physics holds, such as a ragdoll's,
    /// go over all of that.
    /// </summary>
    public void Evaluate(float ahead, Span<JointPose> pose, Span<JointPose> scratch) =>
        Evaluate(ahead, pose, scratch, _held.Progress(ahead));

    /// <summary>
    /// Hands joints to physics. Each is where it is in the skeleton's space, before the root transform, at the tick
    /// before and at this one; between ticks the pose moves from one to the other over
    /// <paramref name="tickSeconds"/>. A joint's weight mixes from the layers, at 0, to physics, at 1. Only joints'
    /// turns are taken, so bones keep their length, but for <paramref name="placed"/>, whose place is taken too.
    /// </summary>
    internal void SetPhysical(ReadOnlySpan<JointPose> from, ReadOnlySpan<JointPose> to, ReadOnlySpan<float> weights, int placed, float tickSeconds)
    {
        int count = Rig.Skeleton.Count;
        if (from.Length != count || to.Length != count || weights.Length != count)
        {
            throw new ArgumentException($"The rig has {count} joints, but got {from.Length}, {to.Length} and {weights.Length}.");
        }

        _held.Set(from, to, weights, placed, tickSeconds);
    }

    /// <summary>Hands every joint physics held back to the layers.</summary>
    internal void ClearPhysical() => _held.Clear();

    /// <summary>
    /// Evaluates, with physics' joints <paramref name="physical"/> of the way from the tick before to the last: 1 for
    /// the pose as of the last tick, or null for what the layers, set joints, turns, looks and reaches give without physics,
    /// which a ragdoll's muscles aim for.
    /// </summary>
    internal void Evaluate(float ahead, Span<JointPose> pose, Span<JointPose> scratch, float? physical)
    {
        var skeleton = Rig.Skeleton;
        if (pose.Length != skeleton.Count || scratch.Length != skeleton.Count)
        {
            throw new ArgumentException($"The rig has {skeleton.Count} joints, but got {pose.Length} and {scratch.Length}.");
        }

        if (ahead != 0 || Joints.ModifierStack?.CopyTick(pose) != true)
        {
            Sample(ahead, pose, scratch);
            Joints.ModifierStack?.Overlay(pose);
        }

        Joints.Apply(pose);
        foreach (var limit in skeleton.Limits)
        {
            ref var rotation = ref pose[limit.Joint].Rotation;
            rotation = limit.Clamp(skeleton.Rest[limit.Joint].Rotation, rotation);
        }

        if (physical is { } amount && _held.IsActive)
        {
            _held.Apply(skeleton.Parents, amount, pose);
        }
    }

    /// <summary>
    /// How far the layers carry and turn the character over this much time, once the rig has root motion, mixed as
    /// the layers mix the root joint: each later layer takes its share from those before. Zero without root motion.
    /// </summary>
    internal RootStep StepOver(float seconds)
    {
        if (Rig.RootTravel is not { } travel)
        {
            return default;
        }

        var sum = Vector3.Zero;
        float turn = 0f;
        float left = 1f;
        var layers = Layers;
        for (int i = layers.Length - 1; i >= 0 && left > 0f; i--)
        {
            var layer = layers[i];
            float share = Math.Clamp(layer.Amount * (layer.Mask?.Weights[travel.CarrierJoint] ?? 1f), 0f, 1f);
            if (share <= 0f)
            {
                continue;
            }

            var step = travel.Over(layer.Clip, layer.Time, layer.Speed, layer.Loops, seconds);
            sum += left * share * step.Travel;
            turn += left * share * step.Turn;
            left *= 1f - share;
        }

        return new RootStep(sum, turn);
    }

    /// <summary>The rest pose with each layer's clip blended over it in turn, <paramref name="ahead"/> seconds after the last tick.</summary>
    internal void Sample(float ahead, Span<JointPose> pose, Span<JointPose> scratch)
    {
        Rig.Skeleton.Rest.AsSpan().CopyTo(pose);
        foreach (ref readonly var layer in Layers)
        {
            var clip = Rig.Clips[layer.Clip];
            clip.Sample(layer.ClipTime(clip, ahead), scratch);
            PoseBlend.Blend(pose, scratch, layer.Amount, layer.Mask?.Weights ?? default(ReadOnlySpan<float>));
        }
    }
}
