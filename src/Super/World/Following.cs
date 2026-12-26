using System.ComponentModel;
using System.Numerics;

namespace Super;

/// <summary>
/// Moves the entity along a spline by itself. Each tick, after Update, the follower advances by
/// <see cref="GameTime.DeltaSeconds"/> and the entity's <see cref="Transform"/> takes its place, and its facing too
/// unless <paramref name="Faces"/> is false. Its size stays as it was. Add <see cref="ByHand"/> to step it yourself.
/// </summary>
/// <param name="Follower">Where it is on which spline, how fast it goes and what it does at the end.</param>
/// <param name="Faces">Whether the entity turns to face the way it's going.</param>
public record struct Following(SplineFollower Follower, bool Faces = true)
{
    internal void Advance(float seconds, ref Transform transform)
    {
        var follower = Follower;
        follower.Advance(seconds);
        Follower = follower;

        var pose = follower.Pose;
        transform.Position = pose.Position;
        if (Faces)
        {
            transform.Rotation = pose.Rotation;
        }
    }
}

/// <summary>How a scene file writes a <see cref="Following"/>: the spline as a content file writes one, and the follower's numbers beside it.</summary>
[WritesComponent(typeof(Following))]
internal readonly record struct FollowingInFile(
    [Description("The path it goes along, as points or knots.")] Spline Spline,
    [Unit("m/s"), Description("How fast it goes. Below zero it goes back towards the start.")] float Speed,
    [Description("What it does at the end: stop, go round again, or turn round and go back.")] SplineLoop Loop = SplineLoop.Once,
    [Unit("m"), Description("How far along the path it starts.")] float Distance = 0f,
    [Description("Whether the entity turns to face the way it's going.")] bool Faces = true)
    : IWrittenComponent
{
    public object ToComponent() => new Following(new SplineFollower(Spline, Speed, Loop, Distance), Faces);

    /// <summary>Where it has got to is where the written one starts.</summary>
    public IWrittenComponent From(object component)
    {
        var following = (Following)component;
        var follower = following.Follower;
        return new FollowingInFile(follower.Spline, follower.Speed, follower.Loop, follower.Distance, following.Faces);
    }
}
