using System.ComponentModel;
using System.Numerics;

namespace Super;

/// <summary>
/// Moves, turns or grows an entity along tweens, with no call from the game: a lift gliding between floors, a door
/// swinging open, a pickup shrinking away. After each Update the tweens it has move on by
/// <see cref="GameTime.DeltaSeconds"/> and write the entity's <see cref="Transform"/>; what it has no tween for is
/// left alone. When every tween has finished, the component is taken off, or the entity destroyed with
/// <see cref="DestroyWhenDone"/>. An endless tween stays on. Add <see cref="ByHand"/> to step it yourself.
/// </summary>
public record struct Tweened
{
    /// <summary>Where the entity goes, counted from its parent like the transform itself.</summary>
    public TweenValue<Vector3>? Position;

    /// <summary>How the entity turns.</summary>
    public TweenValue<Quaternion>? Rotation;

    /// <summary>How the entity's size changes.</summary>
    public TweenValue<Vector3>? Scale;

    /// <summary>Destroys the entity, and its children, once every tween has finished.</summary>
    public bool DestroyWhenDone;

    /// <summary>Moves each tween on and writes the transform. Says whether every tween has finished.</summary>
    internal bool Advance(float seconds, ref Transform transform)
    {
        bool done = true;
        if (Position is { } position)
        {
            position.Advance(seconds);
            transform.Position = position.Value;
            Position = position;
            done &= position.Completed;
        }

        if (Rotation is { } rotation)
        {
            rotation.Advance(seconds);
            transform.Rotation = rotation.Value;
            Rotation = rotation;
            done &= rotation.Completed;
        }

        if (Scale is { } scale)
        {
            scale.Advance(seconds);
            transform.Scale = scale.Value;
            Scale = scale;
            done &= scale.Completed;
        }

        return done;
    }
}

/// <summary>Runs the components that move an entity by themselves, in the loop's <see cref="TickPhase.Movers"/> phase.</summary>
internal sealed class WorldMovers(World world, GameTime time) : ITickHook
{
    public void AfterUpdate(TickPhase phase)
    {
        if (phase != TickPhase.Movers)
        {
            return;
        }

        if (world.Archetypes.TypeIdOrMissing<Tweened>() >= 0)
        {
            Tween();
        }

        // After the tweens, so an entity with both ends up on its spline.
        if (world.Archetypes.TypeIdOrMissing<Following>() >= 0)
        {
            foreach (var row in world.Query<Following, Transform>().Without<ByHand>())
            {
                row.First.Advance(time.DeltaSeconds, ref row.Second);
            }
        }
    }

    private void Tween()
    {
        foreach (var row in world.Query<Tweened, Transform>().Without<ByHand>())
        {
            if (!row.First.Advance(time.DeltaSeconds, ref row.Second))
            {
                continue;
            }

            // Both wait until the loop ends, so the rows being walked stay put.
            if (row.First.DestroyWhenDone)
            {
                world.Destroy(row.Entity);
            }
            else
            {
                world.Remove<Tweened>(row.Entity);
            }
        }
    }
}

/// <summary>One tween as a scene file writes it: where from, where to, how long, and how it eases and repeats.</summary>
internal readonly record struct TweenInFile(
    [Description("Where it starts.")] Vector3 From,
    [Description("Where it ends.")] Vector3 To,
    [Unit("s"), Description("How long one trip takes, above 0.")] float Seconds,
    [Unit("s"), Description("How long it waits before it starts.")] float Delay = 0f,
    [Description("How it speeds up and slows down.")] Easing Easing = Easing.Linear,
    [Description("What it does at the end: stop, start again, or go there and back.")] Repeat Repeat = Repeat.Once)
{
    public TweenValue<T> Make<T>(string name, Func<Vector3, T> value, Func<T, T, float, Easing, TweenValue<T>> between)
        where T : struct
    {
        if (!(Seconds > 0f) || !float.IsFinite(Seconds))
        {
            throw new ArgumentException($"A tweened {name} takes more than 0 seconds, but its seconds is {Seconds}.");
        }

        if (!(Delay >= 0f) || !float.IsFinite(Delay))
        {
            throw new ArgumentException($"A tweened {name} waits 0 seconds or more, but its delay is {Delay}.");
        }

        var tween = between(value(From), value(To), Seconds, Easing).After(Delay);
        return Repeat switch
        {
            Repeat.Loop => tween.Loop(),
            Repeat.Yoyo => tween.Yoyo(),
            _ => tween,
        };
    }

    /// <summary>
    /// A tween as a file writes it, from its start. Null for what a file has no words for: a curve an artist tuned, or
    /// a count of how many times it repeats.
    /// </summary>
    public static TweenInFile? Of<T>(TweenValue<T> tween, Func<T, Vector3> value)
        where T : struct
    {
        var timing = tween.Timing;
        bool counted = timing.Repeat != Repeat.Once && timing.Times != 0;
        return timing.Curve is not null || counted
            ? null
            : new TweenInFile(value(tween.From), value(tween.To), timing.Seconds, timing.Delay, timing.Easing, timing.Repeat);
    }
}

/// <summary>How a scene file writes a <see cref="Tweened"/>: its turn is in degrees round x, y and z, as a transform's is.</summary>
[WritesComponent(typeof(Tweened))]
internal readonly record struct TweenedInFile(
    [Unit("m"), Description("Where it goes, counted from its parent.")] TweenInFile? Position = null,
    [Unit("°"), Description("How far it's turned round its x, y and z, from and to.")] TweenInFile? Rotation = null,
    [Description("How many times its size it is, for each of x, y and z.")] TweenInFile? Scale = null,
    [Description("Destroys the entity once every tween has finished.")] bool DestroyWhenDone = false)
    : IWrittenComponent
{
    public object ToComponent() => new Tweened
    {
        Position = Position?.Make("position", at => at, Tween.Between),
        Rotation = Rotation?.Make("rotation", TransformInFile.Turned, Tween.Between),
        Scale = Scale?.Make("scale", size => size, Tween.Between),
        DestroyWhenDone = DestroyWhenDone,
    };

    /// <summary>Null when one of its tweens is more than a file can write.</summary>
    public IWrittenComponent? From(object component)
    {
        var tweened = (Tweened)component;
        var position = tweened.Position is { } move ? TweenInFile.Of(move, at => at) : null;
        var rotation = tweened.Rotation is { } turn ? TweenInFile.Of(turn, to => TransformInFile.Of(new Transform(default, to, Vector3.One)).Rotation) : null;
        var scale = tweened.Scale is { } grow ? TweenInFile.Of(grow, size => size) : null;
        bool whole = (position is null) == (tweened.Position is null) && (rotation is null) == (tweened.Rotation is null) && (scale is null) == (tweened.Scale is null);
        return whole ? new TweenedInFile(position, rotation, scale, tweened.DestroyWhenDone) : null;
    }
}
