using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// A light that shines every way from a point, such as a candle or a torch, for <see cref="ViewLights.Point"/>. The
/// color is how bright it is on a surface a metre away, and it dims with the square of the distance, reaching nothing
/// at the range, in metres. On an entity, the position counts from its <see cref="Transform"/> and <see cref="Parent"/>, so
/// <c>default</c> sits at the entity; in a view call it is in the world. See "Point and spot lights" in docs/rendering.md.
/// </summary>
[SceneComponent]
public readonly record struct PointLight([OptionalInFiles] Vector3 Position, Vector3 Color, float Range)
{
    /// <summary>
    /// Whether things block it, so it casts shadows. Lights with shadows share an atlas, so the biggest on screen get
    /// the sharpest ones. On unless set.
    /// </summary>
    public bool Shadows { get; init; } = true;

    /// <summary>
    /// How big the glowing part is, in metres: raise it for a light right beside a wall, such as a torch in a
    /// bracket, so the wall isn't blown out. It also softens the shadows. More than 0 and less than the range.
    /// </summary>
    public float Radius { get; init; } = LocalLight.DefaultRadius;

    /// <summary>
    /// How brightly it lights the volumetric fog around it, as a halo: 1 is true to the fog, 0 leaves it out.
    /// </summary>
    public float Volumetric { get; init; } = 1f;

    /// <summary>
    /// Dims it by a drawn curve instead of the square of the distance, for a stylised light: full to a share of its
    /// range, then eased to nothing. The color is then how bright it is right at the light, and it never gets brighter.
    /// Left null, the light is physical. See "Drawn falloff" in docs/rendering.md.
    /// </summary>
    public LightFalloff? Falloff { get; init; }

    /// <summary>
    /// How far it wraps round a surface, from 0 to 1: 0 lights a surface by the angle it faces the light at, and more
    /// lifts grazing angles, so ground lit from a low torch is lit out to the range. Opaque surfaces only.
    /// </summary>
    public float Wrap { get; init; }

    /// <summary>How a bake treats it; see "Light modes" in docs/rendering.md.</summary>
    public LightMode Mode { get; init; } = LightMode.Mixed;

    /// <summary>The light as the renderer takes it, named by <paramref name="key"/>.</summary>
    internal LocalLight ToLocal(int key) => new()
    {
        Key = key,
        Position = Position,
        Radiance = Color,
        Range = Range,
        Radius = Radius,
        CastsShadow = Shadows,
        Volumetric = Volumetric,
        Mode = Mode,
        Falloff = Falloff,
        Wrap = Wrap,
    };
}
