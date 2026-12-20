using System.Numerics;
using Super;

/// <summary>
/// The alley's weather, all simulated on the GPU. Rain falls between the roofs and dies where it lands, throwing up
/// droplets. Rings spread across the wet stone. Water drips off the gutter edges in fat drops, and now and then a
/// cherry petal drifts down from the canopy and stays where it lands.
/// </summary>
public sealed class AlleyEffects(TextureRef dot, TextureRef ripple, TextureRef petals, TextureRef steam)
{
    // The GPU effects run on frame time. Scale emission with speed
    // and extend lifetimes to preserve density. Accelerations scale with speed squared.
    public const float Pace = 0.4f;
    public const float Speed = 0.32f * Pace;
    // Slow the drift and spin together, keeping the same steady-state petal count.
    private const float PetalSpeed = Speed * 0.4f;
    private const float AccelerationScale = Speed * Speed;
    private static readonly Vector3 Water = new(0.62f, 0.7f, 0.82f);

    // Narrow, intermittent glints along the inside lip of each drain.
    public ParticleEmitter Runoff() => new ParticleEmitter(count: 128, lifetime: 1.7f / Pace)
        .Simulated().Rate(52f * Pace).FromBox(new Vector3(.012f, 0f, 12f))
        .Velocity(Pace * new Vector3(0f, 0f, .17f)).Fade(.25f, .4f)
        .Size(.009f, .005f).Color(Water).Opacity(.17f)
        .Sprite(new ParticleSprite(dot) { StretchSeconds = .29f / Pace });

    public ParticleEmitter Steam() => new ParticleEmitter(count: 24, lifetime: 3.6f / Pace, lifetimeSpread: 0.2f)
        .Simulated().Rate(4f * Pace).FromLine(0.09f)
        .Velocity(Pace * new Vector3(0.018f, 0.16f, 0.008f), 0.18f)
        .Wobble(0.044f, 0.62f * Pace).Spin(0.3f * Pace).Fade(0.18f, 0.63f)
        .Size(0.075f, 0.39f).Opacity(0.045f).Sprite(new ParticleSprite(steam));

    /// <summary>Two or three droplets thrown up where a drop lands.</summary>
    private static ParticleEmitter Splash(TextureRef dot, int capacity) =>
        new ParticleEmitter(count: capacity, lifetime: 0.3f / Speed, lifetimeSpread: 0.3f)
        .Simulated()
        .Velocity(Speed * new Vector3(0f, 1.3f, 0f))
        .Scatter(1.1f * Speed)
        .Gravity(9.8f * AccelerationScale)
        .Color(Water)
        .Opacity(0.5f)
        .Size(0.012f, 0.006f)
        .Sprite(new ParticleSprite(dot) { StretchSeconds = 0.03f / Pace });

    /// <summary>
    /// Only the wet stone carries flat rings. A depth collision can be a leaf, a wall or a roof,
    /// so scatter the rings on the road independently of the small impact droplets.
    /// </summary>
    public ParticleEmitter Ripples(float width, float length) =>
        new ParticleEmitter(count: 768, lifetime: 0.55f / Speed, lifetimeSpread: 0.25f)
            .Simulated()
            .Rate(width * length * 18f * Speed)
            .FromBox(new Vector3(width, 0f, length))
            .Color(new Vector3(0.6f, 0.65f, 0.75f))
            .Opacity(0.135f)
            .Size(0.17f, 0.17f, Easing.Linear, spread: 0.55f)
            .Sprite(new ParticleSprite(ripple) { Flat = true, Flipbook = new ParticleFlipbook(4, 4) });

    /// <summary>
    /// Rain over the alley from a sheet <paramref name="size"/> wide and long, leaning a little with the wind. Drops
    /// throw up a small spray on impact.
    /// </summary>
    public ParticleEmitter Rain(Vector3 size, float perSecond) =>
        new ParticleEmitter(count: (int)(perSecond * 1.1f), lifetime: 1.2f / Speed, lifetimeSpread: 0f)
            .Simulated()
            .Rate(perSecond * Speed)
            .FromBox(size)
            .Velocity(Speed * new Vector3(0.35f, -9f, -0.2f), 0.04f)
            .Gravity(9.8f * AccelerationScale)
            .Collide(bounce: 0f, onHit: ParticleHit.Die)
            .OnHit(Splash(dot, (int)MathF.Ceiling(perSecond * .9f)), perHit: 2)
            .Color(Water)
            .Opacity(0.14f)
            .Size(0.008f, 0.008f, Easing.Linear, spread: 0f)
            .Sprite(new ParticleSprite(dot) { StretchSeconds = 0.024f / Pace });

    /// <summary>
    /// Fat drops falling off a gutter edge <paramref name="length"/> metres long, laid along the emitter's x axis,
    /// at <paramref name="perMetre"/> per metre per simulated second.
    /// </summary>
    public ParticleEmitter Drips(float length, float perMetre) =>
        new ParticleEmitter(count: Math.Max(16, (int)(length * perMetre * 2f)), lifetime: 1.4f / Speed, lifetimeSpread: 0.2f)
            .Simulated()
            .Rate(length * perMetre * Speed)
            .FromLine(length)
            .Velocity(Speed * new Vector3(0f, -0.4f, 0f), 0.1f)
            .Gravity(9.8f * AccelerationScale)
            .Collide(bounce: 0f, onHit: ParticleHit.Die)
            // Each gutter has its own child pool. Even a full parent pool splashing
            // in the same tick needs just three droplets per parent.
            .OnHit(Splash(dot, 3 * Math.Max(16, (int)(length * perMetre * 2f))), perHit: 3)
            .Color(Water)
            .Opacity(0.4f)
            .Size(0.016f, 0.016f, Easing.Linear, spread: 0.2f)
            .Sprite(new ParticleSprite(dot) { StretchSeconds = 0.025f / Pace });

    /// <summary>
    /// Cherry petals let go of the canopy, a box <paramref name="size"/> across, a few a second. They flutter down
    /// slowly, turning as they fall, and lie where they land until they fade.
    /// </summary>
    public ParticleEmitter Petals(Vector3 size) =>
        new ParticleEmitter(count: 96, lifetime: 9f / PetalSpeed, lifetimeSpread: 0.25f)
            .Simulated()
            .Rate(8f * PetalSpeed)
            .FromBox(size)
            .Velocity(PetalSpeed * new Vector3(0.1f, -0.15f, 0.05f), 0.2f)
            .Gravity(0.9f * PetalSpeed * PetalSpeed)
            .Drag(2.2f * PetalSpeed)
            .Wobble(0.18f, 0.7f * PetalSpeed)
            .CurlNoise(strength: 0.5f * PetalSpeed * PetalSpeed, size: 0.8f)
            .Wind(PetalSpeed * new Vector3(0.18f, 0f, 0.12f))
            .Spin(2.4f * PetalSpeed)
            .Collide(bounce: 0f, friction: 1f, onHit: ParticleHit.Stick)
            .Fade(0.05f, 0.15f)
            .Size(0.024f, 0.024f, Easing.Linear, spread: 0.25f)
            .Sprite(new ParticleSprite(petals) { Flipbook = new ParticleFlipbook(2, 2) { PickOne = true } });
}
