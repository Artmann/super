namespace Super;

/// <summary>
/// Makes an entity's <see cref="PointLight"/> or <see cref="SpotLight"/> flicker, as a candle, a torch or a failing
/// lamp does: its brightness wavers round what the light says, by <paramref name="Depth"/> at
/// <paramref name="Speed"/> radians a second, with a faster <paramref name="Ripple"/> on top when there is one. The
/// light itself isn't changed: the flicker is worked out as the frame is drawn, from the time on screen, so it's
/// smooth between ticks, repeats from a seed, and needs nothing in Update. It keeps the game's ticks, not
/// <c>GameTime.Scale</c>, so it carries on through slow motion. Lights with no
/// <paramref name="Phase"/> each take one from their entity, so a row of candles doesn't pulse as one; give a phase
/// to choose it.
/// </summary>
[SceneComponent]
public record struct Flicker(float Depth = 0.1f, float Speed = 11f, float? Phase = null, float Ripple = 0f, float RippleSpeed = 23f, float RipplePhase = 0f)
{
    /// <summary>
    /// How bright the light is at this many seconds, as a share of its own brightness: 1 leaves it as it is. It's
    /// never below 0. <paramref name="entity"/> is the id the phase comes from when the flicker gives none. Use it to
    /// make something else waver with the light, such as the glow of the flame's model.
    /// </summary>
    public readonly float At(float seconds, int entity = 0)
    {
        // Steps that never land two lights of neighbouring ids in step.
        float phase = Phase ?? entity * 2.4f;
        float ripplePhase = Phase is null ? RipplePhase + (entity * 1.3f) : RipplePhase;
        return MathF.Max(1f + (Depth * MathF.Sin((seconds * Speed) + phase)) + (Ripple * MathF.Sin((seconds * RippleSpeed) + ripplePhase)), 0f);
    }
}
