using System.Numerics;
using System.Runtime.CompilerServices;

namespace Super;

/// <summary>
/// Describes how a kind of character animates: a looping clip or blend for each base
/// state, such as idle, walk or sit, and a one-shot clip for each action, such as a
/// wave or a shot, which plays over the state on some or all of the joints. Build one
/// per character kind at load, then <see cref="Start"/> an <see cref="Animator"/> per
/// character.
/// </summary>
public sealed class AnimationController<TState, TAction> : AnimationControllerBase
    where TState : struct, Enum
    where TAction : struct, Enum
{
    public AnimationController(Rig rig)
        : base(rig, typeof(TState), typeof(TAction))
    {
    }

    /// <summary>A state that loops one clip. Speed scales its pace.</summary>
    public AnimationController<TState, TAction> State(TState state, ClipRef clip, float speed = 1f)
    {
        Rig.ClipIndex.Check(clip);
        return State(state, new Motion(Rig, [(clip.Index, 0f)]), speed);
    }

    /// <summary>A state that loops a blend from <see cref="Rig.Blend"/>, picked by <see cref="Animator.Parameter"/>.</summary>
    public AnimationController<TState, TAction> State(TState state, Motion motion, float speed = 1f)
    {
        if (motion.Rig != Rig)
        {
            throw new ArgumentException("The motion is for another rig.", nameof(motion));
        }

        CheckSpeed(speed);
        AddState(Index(state), new StateDefinition(motion, speed));
        return this;
    }

    /// <summary>
    /// An action that plays its clip once over the state. A mask keeps it to some joints,
    /// so a wave on the arms leaves the legs walking. It fades in and out over
    /// <paramref name="fadeSeconds"/>.
    /// </summary>
    public AnimationController<TState, TAction> Action(TAction action, ClipRef clip, BoneMask? mask = null, float fadeSeconds = 0.1f, float speed = 1f)
    {
        Rig.ClipIndex.Check(clip);
        if (mask is not null && mask.Rig != Rig)
        {
            throw new ArgumentException("The mask is for another rig.", nameof(mask));
        }

        if (!(fadeSeconds >= 0f))
        {
            throw new ArgumentOutOfRangeException(nameof(fadeSeconds), fadeSeconds, "The fade can't be negative.");
        }

        CheckSpeed(speed);
        AddAction(Index(action), new ActionDefinition(clip.Index, mask, fadeSeconds, speed));
        return this;
    }

    /// <summary>An animator for one character, in this state.</summary>
    public Animator Start(TState state) => new(this, Index(state));

    private static int Index(TState state) => Unsafe.As<TState, int>(ref state);

    private static int Index(TAction action) => Unsafe.As<TAction, int>(ref action);

    private static void CheckSpeed(float speed)
    {
        if (!(speed > 0f))
        {
            throw new ArgumentOutOfRangeException(nameof(speed), speed, "The speed must be more than zero.");
        }
    }
}

/// <summary>The part of a controller that doesn't depend on the game's enums, so an <see cref="Animator"/> needn't either.</summary>
public abstract class AnimationControllerBase
{
    private readonly Dictionary<int, StateDefinition> _states = [];
    private readonly Dictionary<int, ActionDefinition> _actions = [];

    private protected AnimationControllerBase(Rig rig, Type stateType, Type actionType)
    {
        Rig = rig;
        StateType = stateType;
        ActionType = actionType;
    }

    public Rig Rig { get; }

    /// <summary>How long a change of state takes to blend from the old clip to the new, in seconds.</summary>
    public float CrossFadeSeconds { get; set; } = 0.2f;

    /// <summary>Opt in before Start to decay the outgoing pose and velocity over CrossFadeSeconds.</summary>
    public bool InertialBlending { get; set; }

    /// <summary>
    /// How much of the pose a state must have for its clip's events to count, from 0 to 1.
    /// At the default of 0.5, while a walk cross-fades into an idle, the walk's footsteps
    /// stop once the idle has more than half. At 0 every state with any share counts.
    /// Actions count in full however far they've faded in.
    /// </summary>
    public float EventThreshold
    {
        get => _eventThreshold;
        set
        {
            if (!(value >= 0f && value <= 1f))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The event threshold must be from 0 to 1.");
            }

            _eventThreshold = value;
        }
    }

    private float _eventThreshold = 0.5f;

    /// <summary>
    /// Picks the sound a clip event plays, such as a footstep on grass or on stone, from where
    /// it happens and the sound the clip names. Return null to play nothing. Without one, the
    /// clip's sound plays as it is.
    /// </summary>
    public EventSoundPicker? PickSound { get; set; }

    internal Type StateType { get; }

    internal Type ActionType { get; }

    internal int ActionCount => _actions.Count == 0 ? 0 : _actions.Keys.Max() + 1;

    internal StateDefinition GetState(int state) =>
        _states.TryGetValue(state, out var definition)
            ? definition
            : throw new InvalidOperationException($"The controller has no clip for the state {Enum.ToObject(StateType, state)}.");

    internal ActionDefinition GetAction(int action) =>
        _actions.TryGetValue(action, out var definition)
            ? definition
            : throw new InvalidOperationException($"The controller has no clip for the action {Enum.ToObject(ActionType, action)}.");

    /// <summary>An action's clip, speed and the clip's length, throwing for an action the controller has no clip for.</summary>
    internal ActionTiming Timing(int action)
    {
        var definition = GetAction(action);
        return new ActionTiming(definition.Clip, definition.Speed, Rig.Clips[definition.Clip].Duration);
    }

    /// <summary>A state's number, throwing when the enum isn't the controller's states.</summary>
    internal int StateIndex<TState>(TState state) where TState : struct, Enum
    {
        if (typeof(TState) != StateType)
        {
            throw new InvalidOperationException($"The animator's states are {StateType.Name}, not {typeof(TState).Name}.");
        }

        return Unsafe.As<TState, int>(ref state);
    }

    private protected void AddState(int state, StateDefinition definition) => _states[state] = definition;

    private protected void AddAction(int action, ActionDefinition definition)
    {
        if (action < 0)
        {
            throw new ArgumentException("Action enum values must be 0 or more.", nameof(action));
        }

        _actions[action] = definition;
    }
}

/// <summary>
/// Picks the sound for a clip event that names one, such as a footstep, given where in the
/// world it happens. Return the clip's own sound to keep it, another to swap it, or null for none.
/// </summary>
public delegate SoundRef? EventSoundPicker(Vector3 at, AnimationEvent animationEvent, SoundRef sound);

internal sealed record StateDefinition(Motion Motion, float Speed)
{
    /// <summary>How many cycles this much time plays at this parameter, unwrapped, so a long tick can pass several.</summary>
    public float Cycles(float parameter, float seconds)
    {
        float cycle = Motion.CycleSeconds(parameter);
        return cycle > 0f ? seconds * Speed / cycle : 0f;
    }

    /// <summary>Where the cycle is after this much time at this parameter, from 0 to 1.</summary>
    public float Advance(float parameter, float phase, float seconds)
    {
        if (Motion.CycleSeconds(parameter) <= 0f)
        {
            return 0f;
        }

        phase += Cycles(parameter, seconds);
        return phase - MathF.Floor(phase);
    }

    /// <summary>The whole state as layers: its first clip at <paramref name="amount"/>, then its second by the blend.</summary>
    public void AddTo(AnimationPose pose, float parameter, float phase, float amount, float animatorSpeed)
    {
        var (first, second, towards) = Motion.Pick(parameter);
        pose.Add(ClipLayer(first, parameter, phase, amount, animatorSpeed));
        pose.Add(ClipLayer(second, parameter, phase, towards, animatorSpeed));
    }

    /// <summary>One of the state's clips as a looping layer, at the phase, played so its cycle keeps the state's pace.</summary>
    public PoseLayer ClipLayer(int clip, float parameter, float phase, float amount, float animatorSpeed)
    {
        float clipDuration = Motion.Rig.Clips[clip].Duration;
        float cycle = Motion.CycleSeconds(parameter);
        float speed = cycle > 0f ? Speed * animatorSpeed * clipDuration / cycle : 0f;
        return new PoseLayer(clip, phase * clipDuration, speed, amount, Loops: true, Mask: null);
    }
}

internal sealed record ActionDefinition(int Clip, BoneMask? Mask, float FadeSeconds, float Speed)
{
    /// <summary>The action as a layer at this time in its clip, fading in at the start and out at the end.</summary>
    public PoseLayer Layer(float time, float duration, float animatorSpeed)
    {
        float weight = 1f;
        if (FadeSeconds > 0f)
        {
            weight = Math.Clamp(Math.Min(time / FadeSeconds, (duration - time) / FadeSeconds), 0f, 1f);
        }

        return new PoseLayer(Clip, time, Speed * animatorSpeed, weight, Loops: false, Mask);
    }
}
