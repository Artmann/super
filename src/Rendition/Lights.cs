using System.Numerics;

namespace Rendition;

/// <summary>
/// How a light is used once a space has a bake. Mixed is the default, so a light that names no mode
/// behaves as it always did. Until a bake is fresh, every light is drawn live whatever its mode.
/// </summary>
public enum LightMode
{
    /// <summary>Lit live, and also part of any bake.</summary>
    Mixed = 0,

    /// <summary>Lit live only, never part of a bake.</summary>
    Realtime = 1,

    /// <summary>Part of a bake only, so a bake that covers it replaces the live light.</summary>
    Baked = 2,
}

public struct DirectionalLight
{
    /// <summary>How a bake treats this light. Defaults to <see cref="LightMode.Mixed"/>.</summary>
    public LightMode Mode;

    /// <summary>Unit vector pointing from the surface towards the light.</summary>
    public Vector3 Direction;
    public Vector3 Radiance;

    /// <summary>The renderer draws one shadow map, for the first light that sets this.</summary>
    public bool CastsShadow;
}

/// <summary>
/// A way for a point or spot light to dim with distance that is drawn, not physical, for <see cref="LocalLight.Falloff"/>.
/// The light is full from its centre to <paramref name="FadeStart"/>, a share of its range from 0 up to 0.99, and from
/// there eases to nothing at the range. <paramref name="Core"/>, 0 or more, also divides it by 1 + Core × (distance /
/// range)², for a brighter middle and a longer, dimmer tail. The result is raised to <paramref name="Curve"/>, more
/// than 0: under 1 lifts the tail, so the light reads as reaching its range, and over 1 gathers it round the middle.
/// The light is never brighter than its radiance, however near a surface is.
/// </summary>
public readonly record struct LightFalloff(float FadeStart = LightFalloff.DefaultFadeStart, float Curve = 1f, float Core = 0f)
{
    public const float DefaultFadeStart = 0.85f;

    /// <summary>The most a fade start can be, so the fade has some of the range to happen in.</summary>
    public const float MostFadeStart = 0.99f;

    /// <summary>Full to 0.85 of the range, then an even fade.</summary>
    public LightFalloff() : this(DefaultFadeStart, 1f, 0f)
    {
    }
}

/// <summary>
/// The most light a surface shows, for <see cref="LightResponse.Limit"/>, so lights that overlap or sit close to a
/// wall don't burn it out. <paramref name="Most"/> counts in times the surface's base colour, with a white light
/// straight on: 1 shows the colour as painted. Light under <paramref name="Knee"/>, a share of the most from 0 to 1,
/// is left alone, and above it the light bends towards the most without reaching it, so brighter still shows as
/// brighter. A knee of 1 cuts off hard. 0 or less for the most means no limit. With <paramref name="OwnLight"/>, the
/// light a surface shader hands over with lightSurfaceBy counts and bends with the rest; without it, it is left alone,
/// as it always is on a lightmapped surface.
/// </summary>
public readonly record struct LightLimit(float Most, float Knee = LightLimit.DefaultKnee, bool OwnLight = false)
{
    public const float DefaultKnee = 0.6f;
}

/// <summary>
/// Fades point and spot lights out where the suns and the sky already light a surface, for
/// <see cref="LightResponse.Fade"/>, so a torch tuned for the dark doesn't tint sunlit ground. Both count as
/// <see cref="LightLimit.Most"/> does: the lights are full where that light is under <paramref name="Start"/> and gone
/// where it is over <paramref name="End"/>. An end of 0 or less means no fade.
/// </summary>
public readonly record struct LocalLightFade(float Start, float End);

/// <summary>
/// How a frame's opaque surfaces answer to light, for <see cref="PictureSettings.LightResponse"/>: the most they show,
/// and how point and spot lights fade in daylight. Left as it is, there is no limit and no fade.
/// </summary>
public readonly record struct LightResponse(LightLimit Limit, LocalLightFade Fade)
{
    /// <summary>
    /// As the shaders read it. x: the most light, 0 for no limit, and under 0 when the surfaces' own light counts; y: the share of it where the limit starts to bend;
    /// z, w: the sun and sky light at which point and spot lights start to fade and are gone, w 0 for no fade. Either
    /// is left out when it isn't a usable number.
    /// </summary>
    internal Vector4 Pack()
    {
        bool limited = Limit.Most > 0f && float.IsFinite(Limit.Most);
        bool fading = Fade.End > 0f && float.IsFinite(Fade.End) && Fade.Start >= 0f && Fade.Start < Fade.End;
        return new Vector4(
            limited ? (Limit.OwnLight ? -Limit.Most : Limit.Most) : 0f,
            limited ? Math.Clamp(Limit.Knee, 0f, 1f) : 0f,
            fading ? Fade.Start : 0f,
            fading ? Fade.End : 0f);
    }
}

/// <summary>
/// A light at a point, such as a torch, a lamp or a candle, that dims with distance and
/// ends at its range. Given a cone it's a spot, shining one way only. Any number can light
/// a frame, up to <see cref="MaxPerFrame"/>; see "Point and spot lights" in docs/rendering.md.
/// </summary>
public struct LocalLight
{
    /// <summary>The most one frame can have. The renderer throws past this.</summary>
    public const int MaxPerFrame = 1024;

    /// <summary>How a bake treats this light. Defaults to <see cref="LightMode.Mixed"/>.</summary>
    public LightMode Mode;

    /// <summary>
    /// Picks out a light from one frame to the next, so its shadow keeps its sharpness as it
    /// moves. Any number, but no two lights in a frame should share one.
    /// </summary>
    public int Key;

    public Vector3 Position;

    /// <summary>Perpendicular half axes. A tube sets only AreaRight and uses Radius. Both zero for points and spots.</summary>
    public Vector3 AreaRight;
    public Vector3 AreaUp;

    /// <summary>Use the ellipse inscribed in the emitter rectangle.</summary>
    public bool Disk;

    /// <summary>Linear colour times brightness, as it falls on a surface one metre away facing it.</summary>
    public Vector3 Radiance;

    /// <summary>How far the light reaches, in metres. It fades smoothly to nothing there.</summary>
    public float Range;

    /// <summary>The radius a light has when <see cref="Radius"/> is left at 0, in metres.</summary>
    public const float DefaultRadius = 0.1f;

    /// <summary>
    /// How big the glowing part is, in metres, such as a torch's flame. Light can't get much
    /// brighter than it is at this distance, so a bigger radius calms a wall right beside
    /// the light while leaving it as bright a metre away and beyond. A bigger light also
    /// casts softer shadows. 0 means <see cref="DefaultRadius"/>.
    /// </summary>
    public float Radius;

    /// <summary>
    /// Dims the light by a drawn curve instead of the square of the distance; see <see cref="LightFalloff"/>.
    /// <see cref="Radiance"/> is then what falls on a surface right at the light, not a metre away. Left null, the
    /// light is physical. A bake dims every light by the square of the distance.
    /// </summary>
    public LightFalloff? Falloff;

    /// <summary>
    /// How far the light wraps round a surface, from 0 to 1. At 0 a surface is lit by the angle it faces the light at,
    /// which leaves ground lit from a low light dim; more lifts those grazing angles, and at 1 only a surface facing
    /// straight away is dark. It changes the diffuse light of opaque surfaces only, not toon ones.
    /// </summary>
    public float Wrap;

    /// <summary>For a spot, the unit vector it shines along. Ignored for a point light.</summary>
    public Vector3 Direction;

    /// <summary>For a spot, the angle from its axis, in radians, inside which it shines fully.</summary>
    public float InnerAngle;

    /// <summary>
    /// For a spot, the angle from its axis, in radians, where it has faded to nothing; under
    /// π/2. Zero makes a point light, which shines every way.
    /// </summary>
    public float OuterAngle;

    /// <summary>A spot projection or area emission mask. Ignored for a point light and by bakes.</summary>
    public LightCookie? Cookie;

    /// <summary>How far the <see cref="Cookie"/> is turned around the direction, in radians.</summary>
    public float CookieRoll;

    /// <summary>Whether things block it. Shadows are drawn into a shared atlas; see docs/rendering.md.</summary>
    public bool CastsShadow;

    /// <summary>
    /// How strongly it lights the volumetric fog, giving it a halo: 1 is as much as the air
    /// really scatters, 0 leaves it out of the fog, and more makes the halo stronger.
    /// </summary>
    public float Volumetric = 1f;

    public LocalLight()
    {
    }

    /// <summary>Whether it's a spot rather than a point light.</summary>
    public readonly bool IsSpot => OuterAngle > 0f;
}
