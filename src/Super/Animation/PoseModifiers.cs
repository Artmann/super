using System.Numerics;
using Rendition;

namespace Super;

public static class PoseModifierExtensions
{
    extension(AnimationPose pose)
    {
        public PoseModifiers Modifiers => pose.Joints.ModifierStack ??= new PoseModifiers(pose.Rig.Skeleton.Count);

        /// <summary>Run once per tick for standalone poses. Content animators do this automatically.</summary>
        public void UpdateModifiers(GameTime time) => pose.Joints.ModifierStack?.Update(pose, time);
    }
}

public interface IPoseModifier
{
    void Apply(ref PoseContext pose, GameTime time);
}

public sealed class ModifierSlot(IPoseModifier modifier)
{
    public IPoseModifier Modifier { get; } = modifier;
    public bool Enabled { get; set; } = true;
    public float Weight
    {
        get;
        set => field = value >= 0 && value <= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    } = 1;
}

/// <summary>Local edits invalidate model transforms lazily through parent revisions.</summary>
public readonly ref struct PoseContext
{
    private readonly JointPose[] _locals;
    private readonly Matrix4x4[] _models;
    private readonly int[] _revision;
    private readonly int[] _parentRevision;

    internal PoseContext(Skeleton skeleton, Matrix4x4 world, JointPose[] locals, Matrix4x4[] models, (int[] Own, int[] Parent) revisions)
    {
        Skeleton = skeleton;
        World = world;
        _locals = locals;
        _models = models;
        _revision = revisions.Own;
        _parentRevision = revisions.Parent;
        Array.Clear(_revision);
    }

    public Skeleton Skeleton { get; }
    public Matrix4x4 World { get; }
    public JointPose Local(int joint) => _locals[joint];
    public int Parent(int joint) => Skeleton.Parents[joint];
    public JointPose Rest(int joint) => Skeleton.Rest[joint];
    public float Length(int joint) => Rest(joint).Position.Length();

    public void SetLocal(int joint, JointPose local)
    {
        _locals[joint] = local;
        _parentRevision[joint] = -1;
    }

    public Matrix4x4 Model(int joint)
    {
        int parent = Parent(joint);
        var basis = parent < 0 ? Skeleton.RootTransform : Model(parent);
        int version = parent < 0 ? 0 : _revision[parent];
        if (_revision[joint] == 0 || _parentRevision[joint] != version)
        {
            _models[joint] = _locals[joint].Matrix * basis;
            _parentRevision[joint] = version;
            _revision[joint]++;
        }

        return _models[joint];
    }

    public void SetModel(int joint, Matrix4x4 model)
    {
        int parent = Parent(joint);
        if (!Matrix4x4.Invert(parent < 0 ? Skeleton.RootTransform : Model(parent), out var inverse))
        {
            throw new InvalidOperationException("The joint's parent is singular.");
        }

        SetLocal(joint, JointPose.FromMatrix(model * inverse));
    }
}

/// <summary>Ordered tick modifiers. Render samples reuse their local corrections.</summary>
public sealed class PoseModifiers
{
    private readonly List<ModifierSlot> _slots = [];
    private readonly JointPose[] _source, _locals, _before;
    private readonly Matrix4x4[] _models;
    private readonly int[] _revision, _parents;
    private bool _ready;
    internal int Version { get; private set; }

    internal PoseModifiers(int count)
    {
        _source = new JointPose[count];
        _locals = new JointPose[count];
        _before = new JointPose[count];
        _models = new Matrix4x4[count];
        _revision = new int[count];
        _parents = new int[count];
    }

    public Matrix4x4 World { get; set; } = Matrix4x4.Identity;

    public ModifierSlot Add(IPoseModifier modifier)
    {
        ArgumentNullException.ThrowIfNull(modifier);
        var slot = new ModifierSlot(modifier);
        _slots.Add(slot);
        return slot;
    }

    public bool Remove(ModifierSlot slot) => _slots.Remove(slot);

    internal void Update(AnimationPose pose, GameTime time)
    {
        Version++;
        _ready = false;
        if (_slots.Count == 0)
        {
            return;
        }

        pose.Sample(0, _source, _before);
        _source.CopyTo(_locals, 0);
        var context = new PoseContext(pose.Rig.Skeleton, World, _locals, _models, (_revision, _parents));
        foreach (var slot in _slots)
        {
            if (slot.Enabled && slot.Weight > 0)
            {
                Apply(slot, ref context, time);
            }
        }

        _ready = true;
    }

    private void Apply(ModifierSlot slot, ref PoseContext context, GameTime time)
    {
        if (slot.Weight < 1)
        {
            _locals.CopyTo(_before, 0);
        }

        slot.Modifier.Apply(ref context, time);
        if (slot.Weight < 1)
        {
            for (int i = 0; i < _locals.Length; i++)
            {
                context.SetLocal(i, JointPose.Lerp(_before[i], _locals[i], slot.Weight));
            }
        }
    }

    internal bool CopyTick(Span<JointPose> sample)
    {
        if (_ready)
        {
            _locals.CopyTo(sample);
        }

        return _ready;
    }

    internal void Overlay(Span<JointPose> sample)
    {
        if (!_ready)
        {
            return;
        }

        for (int i = 0; i < sample.Length; i++)
        {
            sample[i].Position += _locals[i].Position - _source[i].Position;
            sample[i].Scale += _locals[i].Scale - _source[i].Scale;
            sample[i].Rotation = Quaternion.Normalize(_locals[i].Rotation * Quaternion.Inverse(_source[i].Rotation) * sample[i].Rotation);
        }
    }
}
