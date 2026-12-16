using Rendition;

namespace Super;

/// <summary>
/// How a frame's opaque surfaces answer to light, reached as <see cref="ViewLights.Response"/>: the most light they
/// show, and how point and spot lights fade in daylight. Each lasts for the frame, and without a call there is neither.
/// </summary>
public sealed class ViewLightResponse
{
    internal ViewLightResponse()
    {
    }

    internal LightResponse Value { get; private set; }

    /// <summary>
    /// Limits how much light an opaque surface shows this frame, so lights that overlap or sit close to a wall don't
    /// burn it out. <paramref name="most"/> counts in times the surface's base color under a white light straight on,
    /// so 1 shows the color as painted. Light under <paramref name="knee"/>, a share of the most from 0 to 1, is left
    /// alone; above it the light bends towards the most without reaching it, and a knee of 1 cuts off hard.
    /// Reflections and glow aren't limited. The light a surface shader hands over with lightSurfaceBy is limited with
    /// the rest only with <paramref name="ownLight"/>, and never on a lightmapped surface. Without this call there is no limit. See "Light limit" in
    /// docs/rendering.md.
    /// </summary>
    public void Limit(float most, float knee = LightLimit.DefaultKnee, bool ownLight = false)
    {
        LightChecks.Limit(most, knee);
        Value = Value with { Limit = new LightLimit(most, knee, ownLight) };
    }

    /// <summary>
    /// Fades point and spot lights out on opaque surfaces that the suns and the sky already light this frame, so a
    /// torch tuned for the dark doesn't tint sunlit ground. Both values count as <see cref="Limit"/>'s do: the lights
    /// are full where that light is under <paramref name="start"/> and gone where it is over <paramref name="end"/>.
    /// Without this call they don't fade. See "Light limit" in docs/rendering.md.
    /// </summary>
    public void FadeInDaylight(float start, float end)
    {
        LightChecks.DaylightFade(start, end);
        Value = Value with { Fade = new LocalLightFade(start, end) };
    }

    internal void Clear() => Value = default;
}
