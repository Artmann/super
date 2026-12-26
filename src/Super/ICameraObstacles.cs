namespace Super;

/// <summary>
/// What's in the way of a camera's arm. A rig that follows its target by itself asks one, when a service is
/// registered: Super.Physics registers its own, and a game with walls of its own kind can register another.
/// </summary>
public interface ICameraObstacles
{
    /// <summary>
    /// How far along <paramref name="arm"/> a camera can go before something blocks it, in metres, or null when
    /// nothing does within <paramref name="length"/>.
    /// </summary>
    float? Distance(Ray arm, float length);
}
