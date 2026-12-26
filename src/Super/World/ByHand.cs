namespace Super;

/// <summary>
/// Stops the pieces that move an entity by themselves after Update, so the game can step them itself, in its own
/// order or not at all. Take it off and they run again.
/// </summary>
[SceneComponent]
public readonly record struct ByHand;
