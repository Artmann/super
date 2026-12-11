using System.Numerics;

namespace Super;

/// <summary>
/// The nodes for how an emitter's particles look over their lives. These multiply, starting
/// from one metre wide, white and solid.
/// </summary>
public static class ParticleLooks
{
    /// <summary>
    /// Width in metres from birth to death, eased over the life. Out grows fast at first and
    /// then slows, as a billow does. Spread makes each a little bigger or smaller, as a fraction.
    /// </summary>
    public static ParticleEmitter Size(this ParticleEmitter emitter, float start, float end, Easing easing = Easing.Out, float spread = 0.3f) =>
        emitter.Then(new SizeNode(
            ParticleChecks.NotNegative(start, nameof(start)),
            ParticleChecks.NotNegative(end, nameof(end)),
            easing,
            ParticleChecks.Fraction(spread, nameof(spread), 0.9f)));

    /// <summary>One color all its life, as linear red, green and blue from 0 to 1 like a model's color. The sun, the sky and point and spot lights light it.</summary>
    public static ParticleEmitter Color(this ParticleEmitter emitter, Vector3 color) => emitter.Color(color, color);

    /// <summary>A color blending evenly from birth to death.</summary>
    public static ParticleEmitter Color(this ParticleEmitter emitter, Vector3 start, Vector3 end) => emitter.Gradient((0f, start), (1f, end));

    /// <summary>Colors at points through the life, from 0 at birth to 1 at death, blending between them. The points must go up.</summary>
    public static ParticleEmitter Gradient(this ParticleEmitter emitter, params ReadOnlySpan<(float At, Vector3 Color)> stops) =>
        emitter.Then(GradientOf(stops, nameof(stops)));

    /// <summary>
    /// Two gradients, with each particle its own blend of them all its life, so no two are quite alike: sparks from
    /// white-hot to dull red, or leaves from green to brown. Each is as <see cref="Gradient"/> takes, with points of its own.
    /// </summary>
    public static ParticleEmitter GradientBetween(this ParticleEmitter emitter, ReadOnlySpan<(float At, Vector3 Color)> first,
        ReadOnlySpan<(float At, Vector3 Color)> second) =>
        emitter.Then(new GradientBetweenNode(GradientOf(first, nameof(first)), GradientOf(second, nameof(second))));

    private static GradientNode GradientOf(ReadOnlySpan<(float At, Vector3 Color)> stops, string name)
    {
        if (stops.IsEmpty)
        {
            throw new ArgumentException("A gradient needs at least one color.", name);
        }

        var at = new float[stops.Length];
        var colors = new Vector3[stops.Length];
        for (int i = 0; i < stops.Length; i++)
        {
            at[i] = ParticleStops.Point(stops[i].At, i > 0 ? at[i - 1] : null, "A gradient");
            colors[i] = ParticleChecks.NotNegative(stops[i].Color, name);
        }

        return new GradientNode(at, colors);
    }

    /// <summary>How solid the middle of a particle is at most, from 0 to 1. Overlapping particles add up.</summary>
    public static ParticleEmitter Opacity(this ParticleEmitter emitter, float opacity) =>
        emitter.Then(new OpacityNode(ParticleChecks.Fraction(opacity, nameof(opacity), 1f)));

    /// <summary>
    /// How solid a particle is at points through its life, from 0 at birth to 1 at death, blending between them.
    /// The points must go up. Use it where <see cref="Fade"/> isn't enough, such as a puff that is clear, shows
    /// briefly and is clear again long before it dies.
    /// </summary>
    public static ParticleEmitter OpacityOver(this ParticleEmitter emitter, params ReadOnlySpan<(float At, float Opacity)> stops)
    {
        if (stops.IsEmpty)
        {
            throw new ArgumentException("Opacity over the life needs at least one point.", nameof(stops));
        }

        var at = new float[stops.Length];
        var opacities = new float[stops.Length];
        for (int i = 0; i < stops.Length; i++)
        {
            at[i] = ParticleStops.Point(stops[i].At, i > 0 ? at[i - 1] : null, "An opacity");
            opacities[i] = ParticleChecks.Fraction(stops[i].Opacity, nameof(stops), 1f);
        }

        return emitter.Then(new OpacityStopsNode(at, opacities));
    }

    /// <summary>
    /// Makes each particle shine with its own colour times this, on top of the light that falls
    /// on it, as a flame or a spark does. Past 1 it blooms. Without it particles only show the
    /// light that reaches them.
    /// </summary>
    public static ParticleEmitter Glow(this ParticleEmitter emitter, float strength) =>
        emitter.Then(new GlowNode(ParticleChecks.NotNegative(strength, nameof(strength))));

    /// <summary>Fades in over this part of the life and out over this last part, both from 0 to 1.</summary>
    public static ParticleEmitter Fade(this ParticleEmitter emitter, float fadeIn, float fadeOut) =>
        emitter.Then(new FadeNode(ParticleChecks.Fraction(fadeIn, nameof(fadeIn), 1f), ParticleChecks.Fraction(fadeOut, nameof(fadeOut), 1f)));

    /// <summary>Dips the opacity by up to this fraction, each particle at its own beat, about this many times a second.</summary>
    public static ParticleEmitter Flicker(this ParticleEmitter emitter, float amount, float perSecond) =>
        emitter.Then(new FlickerNode(ParticleChecks.Fraction(amount, nameof(amount), 1f), ParticleChecks.NotNegative(perSecond, nameof(perSecond))));

    /// <summary>Turns each particle at its own speed, up to this many radians a second either way.</summary>
    public static ParticleEmitter Spin(this ParticleEmitter emitter, float radiansPerSecond) =>
        emitter.Then(new SpinNode(ParticleChecks.NotNegative(radiansPerSecond, nameof(radiansPerSecond))));
}
