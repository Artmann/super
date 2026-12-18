using System.Numerics;
using Super;

namespace Forge;

/// <summary>
/// The forge's particles. All but the flames are simulated on the GPU, so they remember where they are: sparks
/// bounce off the floor, rain splashes where it lands, embers curl and die into wisps of smoke, and the sword leaves
/// a trail behind it.
/// </summary>
public static class ForgeEffects
{
    /// <summary>Glowing chips of scale knocked off the iron, tumbling across the floor as models.</summary>
    public static readonly ParticleEmitter Chips = new ParticleEmitter(count: 12, lifetime: 2.5f, lifetimeSpread: 0.3f)
        .Simulated()
        .Burst()
        .FromSphere(0.05f)
        .Cone(Vector3.UnitY, angle: 0.9f, speed: 2.6f)
        .Gravity(9.8f)
        .Collide(bounce: 0.35f, friction: 0.5f)
        .Size(0.05f, 0f, Easing.In, spread: 0.4f)
        .Spin(9f)
        .Model(ModelRef.Cube, color: new Vector3(0.16f, 0.14f, 0.13f));

    /// <summary>A wisp of smoke where an ember goes out.</summary>
    public static readonly ParticleEmitter Wisp = new ParticleEmitter(count: 600, lifetime: 1.4f)
        .Simulated()
        .Velocity(new Vector3(0f, 0.3f, 0f))
        .CurlNoise(strength: 0.6f, size: 0.5f)
        .Color(new Vector3(0.3f, 0.29f, 0.28f))
        .Opacity(0.12f)
        .Fade(0.2f, 0.6f)
        .Size(0.04f, 0.2f);

    /// <summary>Embers lifted off the coals, curling in the hot air until they go out.</summary>
    public static readonly ParticleEmitter Embers = new ParticleEmitter(count: 400, lifetime: 2.2f, lifetimeSpread: 0.4f)
        .Simulated()
        .Rate(70f)
        .FromDisc(0.35f)
        .Velocity(new Vector3(0f, 1.4f, 0f), 0.4f)
        .CurlNoise(strength: 2.5f, size: 0.6f)
        .Drag(0.6f)
        .Color(new Vector3(1f, 0.62f, 0.22f), new Vector3(0.9f, 0.18f, 0.03f))
        .Glow(14f)
        .Flicker(0.5f, 9f)
        .Fade(0.05f, 0.4f)
        .Size(0.02f, 0.008f)
        .OnDeath(Wisp);

    /// <summary>Smoke rolling out of the chimney and drifting off on the wind.</summary>
    public static readonly ParticleEmitter Smoke = new ParticleEmitter(count: 600, lifetime: 6f, lifetimeSpread: 0.2f)
        .Simulated()
        .Rate(70f)
        .FromDisc(0.2f)
        .Velocity(new Vector3(0f, 1f, 0f), 0.2f)
        .CurlNoise(strength: 0.8f, size: 1.2f)
        .Wind(new Vector3(0.7f, 0f, 0.1f))
        .Drag(0.4f)
        .Color(new Vector3(0.35f, 0.33f, 0.32f), new Vector3(0.5f, 0.5f, 0.55f))
        .Opacity(0.35f)
        .Fade(0.1f, 0.5f)
        .Size(0.35f, 1.8f)
        .Spin(0.3f);

    /// <summary>
    /// The trail the quintain's sword leaves as it swings round: one particle a tick, joined up as a ribbon. They all
    /// live as long, so the tail thins away evenly instead of breaking where one dies early.
    /// </summary>
    public static readonly ParticleEmitter Trail = new ParticleEmitter(count: 64, lifetime: 0.4f, lifetimeSpread: 0f)
        .Simulated()
        .Rate(60f)
        .Size(0.24f, 0f, Easing.Linear, spread: 0f)
        .Color(new Vector3(0.65f, 0.85f, 1f), new Vector3(0.25f, 0.45f, 1f))
        .Fade(0f, 0.3f)
        .Glow(4f)
        .Ribbon();

    /// <summary>The forge's fire: flipbook flames dancing over the coals, drawn from their age, and the embers.</summary>
    public static ParticleEffect Fire(TextureRef flames) => new ParticleEffect()
        .Add(new ParticleEmitter(count: 40, lifetime: 0.7f, lifetimeSpread: 0.2f)
            .Over(1f)
            .FromDisc(0.35f)
            .Velocity(new Vector3(0f, 0.7f, 0f))
            .Gravity(new Vector3(0f, 0.6f, 0f))
            .Size(0.9f, 0.4f)
            .Fade(0.1f, 0.4f)
            .Glow(3f)
            .Sprite(new ParticleSprite(flames) { Flipbook = new ParticleFlipbook(4, 4), Unlit = true, Additive = true, StartAngle = 0f }))
        .Add(Embers, offset: new Vector3(0f, 0.1f, 0f));

    /// <summary>One blow of the hammer: a spray of sparks that bounce and skitter over the floor, and chips of scale.</summary>
    public static ParticleEffect Strike(TextureRef dot) => new ParticleEffect()
        .Add(new ParticleEmitter(count: 220, lifetime: 1.3f, lifetimeSpread: 0.4f)
            .Simulated()
            .Burst()
            .FromSphere(0.04f)
            .Cone(Vector3.UnitY, angle: 1.3f, speed: 4f)
            .Scatter(1.5f)
            .Gravity(9.8f)
            .Drag(0.4f)
            .Collide(bounce: 0.45f, friction: 0.3f)
            .Gradient((0f, new Vector3(1f, 0.9f, 0.6f)), (0.4f, new Vector3(1f, 0.5f, 0.12f)), (1f, new Vector3(0.8f, 0.15f, 0.02f)))
            .Glow(14f)
            .Fade(0f, 0.35f)
            .Size(0.022f, 0.008f)
            .Sprite(new ParticleSprite(dot) { Unlit = true, Additive = true, StretchSeconds = 0.04f }))
        .Add(Chips);

    /// <summary>
    /// 100,000 raindrops at most over the whole yard. Each dies where it hits the scene, the roof, the anvil or the
    /// floor, and two droplets splash up from there.
    /// </summary>
    public static ParticleEmitter Rain(TextureRef dot)
    {
        var drop = new ParticleSprite(dot) { StretchSeconds = 0.03f };
        var splash = new ParticleEmitter(count: 48_000, lifetime: 0.35f, lifetimeSpread: 0.3f)
            .Simulated()
            .Velocity(new Vector3(0f, 1.4f, 0f))
            .Scatter(1.2f)
            .Gravity(9.8f)
            .Color(new Vector3(0.6f, 0.7f, 0.85f))
            .Opacity(0.45f)
            .Size(0.014f, 0.008f)
            .Sprite(drop);
        return new ParticleEmitter(count: 100_000, lifetime: 1.6f)
            .Simulated()
            .Rate(60_000f)
            .FromBox(new Vector3(22f, 0f, 16f))
            .Velocity(new Vector3(0.6f, -9f, 0f), 0.05f)
            .Gravity(9.8f)
            .Collide(bounce: 0f, onHit: ParticleHit.Die)
            .OnHit(splash, perHit: 2)
            .Color(new Vector3(0.6f, 0.7f, 0.85f))
            .Opacity(0.14f)
            .Size(0.009f, 0.009f, Easing.Linear, spread: 0f)
            .Sprite(drop);
    }
}
